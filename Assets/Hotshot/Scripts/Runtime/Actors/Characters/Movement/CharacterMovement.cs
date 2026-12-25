using System;
using KinematicCharacterController;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.World;

namespace Hotshot.Characters
{
    /// <summary>
    /// OWNER-ONLY: Moves the character with Kinematic Character Controller (KCC), on the machine that owns it
    /// (the player's own machine, or the server for an NPC).
    ///
    /// KCC handles the collision solving (sliding along walls, steps, slopes, ground snapping)
    /// in FixedUpdate. This class answers its questions: "what velocity now?" (UpdateVelocity)
    /// and "can I collide with this?" (IsColliderValidForCollisions).
    ///
    /// - Runs only on the owner. On other machines the motor stays off and the capsule is just
    ///   a collider; the NetworkTransform (Authority Mode = Owner) moves it.
    /// - Never pushes rigidbodies (KCC's Interactive Rigidbody Handling must be OFF): vehicles
    ///   and pickups block the character like walls.
    /// - Vehicles are solid to the character, but physics ignores Player vs Vehicle (Project Settings > Physics).
    ///   Otherwise the physics engine treats a rider's capsule as an immovable wall: on the host, a client's
    ///   capsule lags a little behind the moving truck, so the truck drags against it and logs impacts. KCC
    ///   does its own collision queries, so Solid Layers adds the vehicle layer back for the character alone.
    /// - Rides whatever rigidbody it stands on (the truck bed) in that body's own space: before each step the
    ///   character is put back on its spot on the body as the body is NOW, and each frame it's drawn on its spot
    ///   on the body as RENDERED. So the truck can't move out from under it between steps (no shaking, no
    ///   tailgate sliding into it at speed), and other machines get its spot on the truck (CharacterMovement.Net.cs), not a
    ///   world position that's already out of date. Jumping keeps you with the truck while you're above it;
    ///   leaving it (jumping off the side, landing elsewhere) keeps the truck's momentum.
    /// - Publishes movement/aim to CharacterRoot so other machines can animate it.
    /// </summary>
    [RequireComponent(typeof(KinematicCharacterMotor))]
    [RequireComponent(typeof(CharacterRoot))]
    public sealed partial class CharacterMovement : NetworkBehaviour, ICharacterController
    {
        [SerializeField] private MovementSettings settings;

        /// <summary>Walk/run/sprint speeds etc. Read by CharacterLocomotionAnimation to map speed to the locomotion blend.</summary>
        public MovementSettings Settings => settings;

        [Tooltip("Layers the character stands on and is blocked by even though physics ignores them for the Player layer " +
                 "(Vehicle). The character controller adds these to the layers it collides with.")]
        [SerializeField] private LayerMask solidLayers;

        [Tooltip("Turns the view when the ground you stand on turns (e.g. a wagon taking a corner)")]
        [SerializeField] private bool turnWithPlatform = true;

        [Tooltip("In the air, you stay with the vehicle you jumped from while within this far (m) of its outline " +
                 "(seen from above). Further out, you've left it and keep its momentum.")]
        [Unit("m")][SerializeField, Min(0f)] private float deckAirMargin = 0.4f;

        [Tooltip("...and while no higher than this (m) above its top.")]
        [Unit("m")][SerializeField, Min(0f)] private float deckAirHeight = 4f;

        private KinematicCharacterMotor _motor;
        private CharacterRoot _player;
        private CharacterAim _aim;

        // Latest input (set every frame by CharacterControl, used every physics step)
        private Vector2 _move;
        private float _yaw;
        private bool _jump, _run, _crouch;

        // Sprint: Shift held while moving forward for sprintDelay seconds
        private float _sprintHoldTime;
        private Vector3 _shove;            // owner: a stagger's shove, added on the next physics step
        private Vector3 _launch;           // owner: a gun's kick (OwnerLaunch), added on the next physics step
        private float _staggerUntil;       // owner: Time.time the stagger ends
        private bool _sprinting;

        /// <summary>Owner: actually sprinting this frame (not just holding Shift).</summary>
        public bool IsSprinting => _sprinting;

        /// <summary>
        /// Owner: scales every gait's speed (something heavy in your hands: CharacterInteraction sets it from the
        /// load). 1 = normal. Below 0.95 you can't sprint.
        /// </summary>
        public float SpeedScale { get; set; } = 1f;

        /// <summary>OWNER: touched down after being in the air, falling at this speed (m/s, positive). Physics step.</summary>
        public event Action<float> Landed;

        /// <summary>OWNER: hit a wall, a ceiling or anything else of the world too steep to stand on: our velocity just before, and
        /// the way it faces. However gently, and as long as we push against it. Physics step.</summary>
        public event Action<Vector3, Vector3> HitWall;

        // Vertical speed during the last airborne step, for Landed (KCC removes it when we hit the ground).
        private float _airVerticalSpeed;

        // Moving ground (platform, "deck") we're on: we live in its local space while on it
        private Rigidbody _platform;
        private Vector3 _platformLocalPos;   // our spot in the platform's space after the last step
        private Vector3 _prevLocalPos;       // ...and after the step before (to draw between steps)
        private Vector3 _lastPlatformPos;    // platform position last step
        private Vector3 _platformVelocity;   // how fast the platform is moving: kept as momentum when we leave it
        private Bounds _deckBounds;          // the platform's outline, in its space
        private NetworkObject _deckObject;   // sent to other machines (CharacterMovement.Net.cs)
        private float _renderYaw;            // platform heading as last drawn (turns the view)
        private bool _warnedNoDeckObject;

        // Held object: never collide with what we carry
        private Transform _held;

        /// <summary>False while seated (CharacterRiding turns the motor off).</summary>
        public bool IsActive => _motor != null && _motor.enabled;

        /// <summary>OWNER: the moving body we're standing on (a truck bed), or null.</summary>
        public Rigidbody Platform => _platform;

        private void Awake()
        {
            _motor = GetComponent<KinematicCharacterMotor>();
            _player = GetComponent<CharacterRoot>();
            _aim = GetComponent<CharacterAim>();

            _motor.CharacterController = this;
            _motor.InteractiveRigidbodyHandling = false; // we never push rigidbodies; see class summary
        }

        private void Start()
        {
            // After every Awake: KCC builds CollidableLayers from the physics matrix in its own Awake.
            _motor.CollidableLayers |= solidLayers;

            int vehicleLayer = LayerMask.NameToLayer("Vehicle");
            if (vehicleLayer >= 0 && (_motor.CollidableLayers & (1 << vehicleLayer)) == 0)
                Debug.LogError($"[CharacterMovement] {name}: the character doesn't collide with the Vehicle layer: it will fall " +
                               "through vehicles and walk through them. Add Vehicle to Solid Layers.", this);
        }

        public override void OnNetworkSpawn()
        {
            _player.HeldChanged += OnHeldChanged;
            OnHeldChanged(_player.Held);

            if (IsOwner)
            {
                _motor.SetPosition(transform.position); // start exactly where we spawned
                _motor.enabled = true;
            }
            else
            {
                _motor.enabled = false; // remote copies: the network moves us; the capsule just collides
            }
        }

        public override void OnNetworkDespawn()
        {
            _player.HeldChanged -= OnHeldChanged;
        }

        private void OnHeldChanged(NetworkObject held) => _held = held != null ? held.transform : null;

        // ============================================================
        // INPUT (owner, every frame from CharacterControl)
        // ============================================================

        /// <summary>Store this frame's input; KCC applies it in the next physics step. Also publishes state.</summary>
        public void Move(Vector2 move, float yaw, float pitch, bool jump, bool run, bool crouch, float dt)
        {
            if (!IsOwner || settings == null) return;

            _move = Vector2.ClampMagnitude(move, 1f);
            _yaw = yaw;
            _jump = jump;
            _run = run;
            _crouch = crouch;
            UpdateSprint(dt);

            PublishState(pitch);
        }

        /// <summary>
        /// Running (Shift) turns into sprinting after Shift has been held for sprintDelay while moving forward.
        /// Letting go of Shift, crouching, or no longer pushing forward drops straight back (and restarts the delay).
        /// </summary>
        private void UpdateSprint(float dt)
        {
            bool pushingForward = _move.y >= settings.sprintMinForward;

            if (_run && pushingForward && !_crouch && IsActive && SpeedScale >= 0.95f && !IsStaggered)
                _sprintHoldTime += dt;
            else
                _sprintHoldTime = 0f;

            _sprinting = _sprintHoldTime >= settings.sprintDelay;
        }

        private void PublishState(float pitch)
        {
            bool active = IsActive;
            Vector3 selfVelocity = active ? _motor.BaseVelocity : Vector3.zero;
            float horizSpeed = Vector3.ProjectOnPlane(selfVelocity, Vector3.up).magnitude;

            _player.OwnerSetMotion(new CharacterMotion
            {
                Move = active ? _move : Vector2.zero,
                Speed = horizSpeed < 0.01f ? 0f : horizSpeed,
                Grounded = !active || _motor.GroundingStatus.IsStableOnGround,
                Jumping = active && Vector3.Dot(selfVelocity, Vector3.up) > 1f,
                Crouching = active && _crouch,
                Sprinting = active && _sprinting,
                AimYaw = _yaw,
                AimPitch = pitch,
            });
        }

        // ============================================================
        // KCC CALLBACKS (owner, physics step)
        // ============================================================

        public void UpdateVelocity(ref Vector3 currentVelocity, float deltaTime)
        {
            if (settings == null || deltaTime <= 0f) return;

            Vector3 up = _motor.CharacterUp;
            bool grounded = _motor.GroundingStatus.IsStableOnGround;

            // A stagger's shove (CharacterMovement.Net.cs), flat: KCC keeps us on the ground.
            if (_shove != Vector3.zero)
            {
                currentVelocity += Vector3.ProjectOnPlane(_shove, up);
                _shove = Vector3.zero;
            }
            bool staggered = IsStaggered;
            Vector3 launch = grounded ? Vector3.zero : _launch;   // a gun's kick only throws us in the air
            _launch = Vector3.zero;

            // Our own velocity (the platform's motion isn't in it: we're moved with the platform by position).
            Vector3 self = currentVelocity;
            Vector3 horizontal = Vector3.ProjectOnPlane(self, up);
            float vertical = Vector3.Dot(self, up);

            // ---- Horizontal: accelerate toward the input direction ----
            bool hasInput = _move.sqrMagnitude > 0.0001f;
            float targetSpeed = _crouch ? settings.crouchSpeed
                              : _sprinting ? settings.sprintSpeed
                              : _run ? settings.runSpeed
                              : settings.walkSpeed;
            targetSpeed *= Mathf.Clamp01(SpeedScale);
            if (staggered) targetSpeed *= settings.staggerControl;
            Vector3 desired = Quaternion.Euler(0f, _yaw, 0f) * new Vector3(_move.x, 0f, _move.y) * targetSpeed;

            float accel = grounded
                ? (hasInput ? settings.groundAccel : settings.groundDecel)
                : (hasInput ? settings.airAccel : settings.airDecel);
            if (staggered && grounded) accel = settings.staggerDecel;   // the shove slides out, whatever you press
            horizontal = Vector3.MoveTowards(horizontal, desired, accel * deltaTime);

            // ---- Vertical ----
            if (grounded)
            {
                vertical = 0f; // KCC keeps us snapped to the ground
                if (_jump)
                {
                    vertical = settings.jumpSpeed;
                    _motor.ForceUnground(); // stop ground snapping from cancelling the jump
                    grounded = false;
                }
            }
            else
            {
                vertical += settings.gravity * deltaTime;
            }

            // A gun's kick, in the air: on top of everything else. Upward, it stops a fall, so each shot straight down
            // throws us the same height.
            if (launch != Vector3.zero)
            {
                horizontal += Vector3.ProjectOnPlane(launch, up);
                float lift = Vector3.Dot(launch, up);
                vertical = lift > 0f ? Mathf.Max(vertical, 0f) + lift : vertical + lift;
            }

            // A bounce pad underfoot: straight up, whatever else we were doing. Moving across the ground is kept.
            BouncePad pad = PadUnderfoot;
            if (pad != null)
            {
                vertical = pad.SpeedAgainst(settings.gravity);
                _motor.ForceUnground();
                grounded = false;
            }

            if (!grounded) _airVerticalSpeed = vertical;

            // On the ground, follow the slope instead of walking into it.
            if (grounded && horizontal.sqrMagnitude > 0f)
                horizontal = _motor.GetDirectionTangentToSurface(horizontal, _motor.GroundingStatus.GroundNormal) * horizontal.magnitude;

            currentVelocity = horizontal + up * vertical;
        }

        public void UpdateRotation(ref Quaternion currentRotation, float deltaTime)
        {
            // The root never rotates: the camera's yaw pivot turns the view, and
            // CharacterLocomotionAnimation turns the body model. Keep the capsule upright.
            currentRotation = Quaternion.identity;
        }

        public void BeforeCharacterUpdate(float deltaTime)
        {
            ApplyTeleport();   // a teleport waiting (CharacterMovement.Teleport.cs)
            if (_platform == null) return;

            // A kinematic copy (client) is moved by its transform; make sure its colliders are there before we
            // collide with them. (Auto Sync Transforms is off.)
            if (_platform.isKinematic) Physics.SyncTransforms();

            Vector3 platformPos = PlatformPosition;
            if (deltaTime > 0f) _platformVelocity = (platformPos - _lastPlatformPos) / deltaTime;
            _lastPlatformPos = platformPos;

            // Back onto our spot on the platform as it is now: the platform's own motion never has to be swept.
            _motor.SetPosition(FromPlatformSpace(_platformLocalPos));
        }

        public void AfterCharacterUpdate(float deltaTime)
        {
            UpdateDeck();

            // Remember where we ended up on the platform, and tell the other machines.
            if (_platform != null)
            {
                _prevLocalPos = _platformLocalPos;
                _platformLocalPos = ToPlatformSpace(_motor.TransientPosition);
                if (_deckObject != null) OwnerSetDeck(_deckObject, _platformLocalPos);
            }
        }

        public bool IsColliderValidForCollisions(Collider coll)
        {
            // Walk through what we're carrying (it's held in front of us).
            if (_held != null && coll.transform.IsChildOf(_held)) return false;
            return true;
        }

        public void OnMovementHit(Collider hitCollider, Vector3 hitNormal, Vector3 hitPoint, ref HitStabilityReport report)
        {
            // Not bodies: a vehicle's hit is CharacterRagdoll's to judge, and the rest give way or hit back themselves.
            // Nor the top of a bounce pad too steep to stand on: it throws us instead.
            bool ontoPad = Vector3.Dot(hitNormal, _motor.CharacterUp) > 0.1f && BouncePad.Of(hitCollider) != null;
            if (!report.IsStable && !ontoPad && HitWall != null && WorldBodies.Of(hitCollider) == null)
                HitWall(_motor.BaseVelocity, hitNormal);

            // Hit a ceiling while going up: stop rising.
            if (!report.IsStable && Vector3.Dot(hitNormal, _motor.CharacterUp) < -0.5f)
            {
                Vector3 v = _motor.BaseVelocity;
                float up = Vector3.Dot(v, _motor.CharacterUp);
                if (up > 0f) _motor.BaseVelocity = v - _motor.CharacterUp * up;
            }
        }

        /// <summary>The bounce pad we're touching with our feet, or null.</summary>
        private BouncePad PadUnderfoot =>
            _motor.GroundingStatus.FoundAnyGround ? BouncePad.Of(_motor.GroundingStatus.GroundCollider) : null;

        public void PostGroundingUpdate(float deltaTime)
        {
            // Just landed: report how fast we were falling. Not on a bounce pad: it throws us this same step, unhurt.
            if (PadUnderfoot == null && _motor.GroundingStatus.IsStableOnGround && !_motor.LastGroundingStatus.IsStableOnGround)
            {
                Landed?.Invoke(Mathf.Max(0f, -_airVerticalSpeed));
                _airVerticalSpeed = 0f;
            }
        }

        // Unused KCC callbacks
        public void OnGroundHit(Collider hitCollider, Vector3 hitNormal, Vector3 hitPoint, ref HitStabilityReport report) { }
        public void ProcessHitStabilityReport(Collider hitCollider, Vector3 hitNormal, Vector3 hitPoint,
            Vector3 atCharacterPosition, Quaternion atCharacterRotation, ref HitStabilityReport report)
        { }
        public void OnDiscreteCollisionDetected(Collider hitCollider) { }

        // ============================================================
        // MOVING GROUND
        // ============================================================

        /// <summary>
        /// After each step: get on a platform we've landed on, or leave the one we're on (landed elsewhere, or in the
        /// air and no longer over it). Leaving keeps its momentum, as if we'd been carried by it.
        /// </summary>
        private void UpdateDeck()
        {
            var grounding = _motor.GroundingStatus;
            Rigidbody ground = grounding.IsStableOnGround && grounding.GroundCollider != null
                ? grounding.GroundCollider.attachedRigidbody
                : null;

            if (_platform != null)
            {
                bool leave = grounding.IsStableOnGround
                    ? ground != _platform                                  // standing on something else
                    : !OverDeck(ToPlatformSpace(_motor.TransientPosition)); // in the air, off to the side or far above
                if (leave) LeavePlatform(keepMomentum: true);
            }

            if (_platform == null && ground != null) EnterPlatform(ground);
        }

        private void EnterPlatform(Rigidbody body)
        {
            _platform = body;
            _platformLocalPos = _prevLocalPos = ToPlatformSpace(_motor.TransientPosition);
            _lastPlatformPos = PlatformPosition;
            _platformVelocity = Vector3.zero;
            _renderYaw = _platform.transform.eulerAngles.y;
            _deckBounds = MeasureDeck(body);

            _deckObject = body.GetComponentInParent<NetworkObject>();
            if (_deckObject == null && !_warnedNoDeckObject)
            {
                _warnedNoDeckObject = true;
                Debug.LogWarning($"[CharacterMovement] Standing on '{body.name}', which has no NetworkObject: other machines " +
                                 "will see us by world position, lagging behind it if it moves.", body);
            }
        }

        private void LeavePlatform(bool keepMomentum)
        {
            if (_platform == null) return;
            if (keepMomentum) _motor.BaseVelocity += _platformVelocity;
            _platform = null;
            _deckObject = null;
            _platformVelocity = Vector3.zero;
            OwnerClearDeck();
        }

        /// <summary>
        /// Forget the platform without keeping its momentum: we're being moved somewhere else on purpose
        /// (sat in a seat, put at a vehicle's exit point). CharacterRiding calls this.
        /// </summary>
        public void ForgetPlatform() => LeavePlatform(keepMomentum: false);

        /// <summary>The platform's outline in its own space, from its solid colliders.</summary>
        private Bounds MeasureDeck(Rigidbody body)
        {
            bool any = false;
            var bounds = new Bounds();
            foreach (Collider c in body.GetComponentsInChildren<Collider>())
            {
                if (c.isTrigger || c.attachedRigidbody != body) continue;
                Bounds w = c.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = new Vector3(
                        (i & 1) == 0 ? w.min.x : w.max.x,
                        (i & 2) == 0 ? w.min.y : w.max.y,
                        (i & 4) == 0 ? w.min.z : w.max.z);
                    Vector3 local = ToPlatformSpace(corner);
                    if (!any) { bounds = new Bounds(local, Vector3.zero); any = true; }
                    else bounds.Encapsulate(local);
                }
            }
            return bounds;
        }

        /// <summary>In the air but still with the platform: within its outline (plus margin) and not far above it.</summary>
        private bool OverDeck(Vector3 local)
        {
            Vector3 min = _deckBounds.min, max = _deckBounds.max;
            return local.x > min.x - deckAirMargin && local.x < max.x + deckAirMargin
                && local.z > min.z - deckAirMargin && local.z < max.z + deckAirMargin
                && local.y > min.y - 1f && local.y < max.y + deckAirHeight;
        }

        /// <summary>
        /// Per-frame presentation. CharacterRoot calls this, in its frame order.
        /// The owner: drawn on its spot on the platform as it's rendered this frame (between the last two steps'
        /// spots), after KCC's own interpolation; the view turns as the platform turns.
        /// Remote copies: placed on their spot on our copy of the deck they're on (CharacterMovement.Net.cs).
        /// </summary>
        internal void LateTick()
        {
            if (!IsOwner)
            {
                RemoteDeckTick();
                return;
            }
            if (_platform == null || !IsActive) return;

            Transform platform = _platform.transform;   // rendered pose: interpolated on the host, network-moved on clients
            float t = Time.fixedDeltaTime > 0f ? Mathf.Clamp01((Time.time - Time.fixedTime) / Time.fixedDeltaTime) : 1f;
            Vector3 local = Vector3.Lerp(_prevLocalPos, _platformLocalPos, t);
            transform.position = platform.position + platform.rotation * local;

            float yaw = platform.eulerAngles.y;
            float delta = Mathf.DeltaAngle(_renderYaw, yaw);
            _renderYaw = yaw;
            if (turnWithPlatform && _aim != null && Mathf.Abs(delta) > 0.0001f) _aim.AddYaw(delta);
        }

        // Simulated bodies (host): the physics pose. Kinematic copies (clients): the transform,
        // which is what the network moves.
        private Vector3 PlatformPosition => _platform.isKinematic ? _platform.transform.position : _platform.position;
        private Quaternion PlatformRotation => _platform.isKinematic ? _platform.transform.rotation : _platform.rotation;

        private Vector3 ToPlatformSpace(Vector3 world) =>
            Quaternion.Inverse(PlatformRotation) * (world - PlatformPosition);

        private Vector3 FromPlatformSpace(Vector3 local) =>
            PlatformPosition + PlatformRotation * local;
    }
}
