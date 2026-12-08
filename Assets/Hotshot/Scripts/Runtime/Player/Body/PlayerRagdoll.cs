using KinematicCharacterController;
using UnityEngine;
using Hotshot.Core;
using Hotshot.Vehicles;

namespace Hotshot.Player
{
    /// <summary>
    /// Knocks the player down as a ragdoll, then stands them back up. EXPERIMENTAL (proto/ragdoll).
    ///
    /// Up (normally): the bone rigidbodies made by Unity's Ragdoll Wizard are kinematic with their colliders off, so
    /// they cost nearly nothing and touch nothing. The animation drives the body as usual.
    ///
    /// Knocked down (the owner decides, from three triggers checked every physics step):
    ///   - hit by a vehicle moving faster than Vehicle Hit Speed (its speed comes from its synced state, so every
    ///     machine agrees how hard it was): launched with the vehicle's velocity, pushed away and up;
    ///   - thrown from a deck: the truck you're riding loses Throw Speed Drop within Throw Window (a hard crash):
    ///     you keep the speed it had;
    ///   - a fall landing faster than Fall Speed.
    /// The character controller and Animator stop, the bones go limp with the launch velocity, and your camera
    /// orbits the body. Only the owner simulates it: other machines show the owner's bone pose (synced each network
    /// tick, only while down), so everyone sees the same fall. See PlayerRagdoll.Net.cs.
    ///
    /// The physics bodies live in a separate, invisible skeleton outside the player (PlayerRagdoll.Skeleton.cs);
    /// while down, the visible bones copy it. The player's root follows the body along the ground under the pelvis
    /// every physics step, so the root, the NetworkTransform, the hitbox and the eyes are always where the body
    /// is, and moving the root can never disturb the physics.
    ///
    /// Getting up: once the body has been down Min Down Time and has settled (or after Max Down Time), the
    /// physics skeleton switches off, the controller starts again (the root is already there), and the bones
    /// blend from where they fell back into the animation over Blend Time.
    ///
    /// While down: no input except looking. The upright hitbox stays on the root, so it's where the body is.
    /// Bone colliders are only on while the owner's body is limp (other machines never turn them on).
    /// Setup: run the Ragdoll Wizard on the body; add a "Ragdoll" physics layer (see the branch notes).
    ///
    /// Every switch between Up, Down and GettingUp goes through SetPhase (PlayerRagdoll.Phases.cs), which does all
    /// the toggling in one place and checks the result. PlayerRagdoll.Net.cs syncs it; PlayerRagdoll.Debug.cs
    /// feeds the F3 readout.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class PlayerRagdoll : NetBehaviour
    {
        [Header("Body")]
        [Tooltip("The hips bone (the Ragdoll Wizard's Pelvis). Empty = the humanoid Animator's Hips.")]
        [SerializeField] private Transform pelvis;
        [Tooltip("Physics layer for the bone colliders. Must collide with the world and vehicles, not with Player.")]
        [SerializeField] private string ragdollLayer = "Ragdoll";

        [Header("Knocked down: hit by a vehicle")]
        [Tooltip("A vehicle moving at least this fast (m/s) where it touches you knocks you down.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float vehicleHitSpeed = 6f;
        [Tooltip("Share of the vehicle's velocity you're launched with.")]
        [SerializeField, Range(0f, 2f)] private float hitCarry = 0.9f;
        [Tooltip("Extra push away from the vehicle (m/s).")]
        [Unit("m/s")][SerializeField, Min(0f)] private float hitPushAway = 3f;
        [Tooltip("Upward pop (m/s), plus Hit Lift Per Speed for every m/s of the vehicle.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float hitLift = 2f;
        [SerializeField, Min(0f)] private float hitLiftPerSpeed = 0.15f;
        [Tooltip("How far (m) outside your capsule a vehicle counts as touching you.")]
        [Unit("m")][SerializeField, Min(0f)] private float hitReach = 0.3f;

        [Header("Knocked down: thrown from a deck")]
        [Tooltip("The truck you're riding losing this much speed (m/s)...")]
        [Unit("m/s")][SerializeField, Min(0.1f)] private float throwSpeedDrop = 6f;
        [Tooltip("...within this many seconds throws you off.")]
        [Unit("s")][SerializeField, Min(0.02f)] private float throwWindow = 0.3f;
        [Tooltip("Upward pop (m/s) when thrown.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float throwLift = 1.5f;

        [Header("Knocked down: falls")]
        [Tooltip("Landing faster than this (m/s) knocks you down. 14 m/s is a fall of about 10 m.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float fallSpeed = 14f;

        [Header("Knocked down: how the body flies")]
        [Tooltip("Spin (rad/s) per m/s of the push, when the push lands off the body's middle (a bumper at the " +
                 "legs sweeps them forward and the upper body back). Without it, everything flies as one stiff piece.")]
        [SerializeField, Min(0f)] private float tumblePerSpeed = 0.35f;
        [Tooltip("Most spin (rad/s) a knockdown can start with.")]
        [SerializeField, Min(0f)] private float maxTumble = 12f;
        [Tooltip("Each limb gets a random extra velocity of this share of the launch speed, so arms and legs flail " +
                 "on the way instead of holding the pose they were hit in.")]
        [SerializeField, Range(0f, 1f)] private float flailPerSpeed = 0.2f;
        [Tooltip("Random extra spin (rad/s) per limb.")]
        [SerializeField, Min(0f)] private float flailSpin = 6f;

        [Header("Getting up")]
        [Unit("s")][SerializeField, Min(0f)] private float minDownTime = 1f;
        [Tooltip("Up anyway after this long, settled or not.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float maxDownTime = 4f;
        [Tooltip("The pelvis moving slower than this (m/s)...")]
        [Unit("m/s")][SerializeField, Min(0f)] private float settleSpeed = 0.4f;
        [Tooltip("...for this long counts as settled.")]
        [Unit("s")][SerializeField, Min(0f)] private float settleTime = 0.5f;
        [Tooltip("Seconds to blend from the fallen pose back into the animation.")]
        [Unit("s")][SerializeField, Min(0.01f)] private float blendTime = 0.3f;

        [Header("Camera while down")]
        [Unit("m")][SerializeField, Min(0.5f)] private float orbitDistance = 4f;
        [Unit("m")][SerializeField] private float orbitHeight = 0.6f;

        private enum Phase { Up, Down, GettingUp }

        private PlayerRoot _player;
        private Animator _animator;
        private float _hipHeight;          // hips above the root when standing (bind pose)
        private bool _ready;
        private bool _pendingFall;         // a hard landing, knocked down on the next physics step
        private Vector3 _pendingLaunch;

        private Phase _phase = Phase.Up;
        private float _downTime, _stillTime;
        private Vector3 _launch;           // owner: the velocity the next knockdown starts with...
        private Vector3 _impactPoint;      // ...where it was pushed (world)...
        private Vector3 _push;             // ...and which way, how hard (m/s), at that point
        private Vector3 _getUpPos;         // owner: where the next get-up puts the root

        // Getting up: the fallen pose, blended out
        private Quaternion[] _fallenRot = new Quaternion[0];
        private Vector3 _fallenPelvisPos;
        private Quaternion _fallenPelvisRot;
        private float _blend;

        /// <summary>Knocked down or getting up: no input but looking.</summary>
        public bool IsDown => _phase != Phase.Up;

        /// <summary>Limp: the animation is off (PlayerRoot skips the body's animation steps).</summary>
        public bool IsLimp => _phase == Phase.Down;

        // ============================================================
        // SETUP
        // ============================================================

        private void Awake()
        {
            _player = GetComponent<PlayerRoot>();
            _animator = GetComponentInChildren<Animator>();
            if (pelvis == null && _animator != null && _animator.isHuman)
                pelvis = _animator.GetBoneTransform(HumanBodyBones.Hips);

            if (pelvis == null)
            {
                Debug.LogError($"[PlayerRagdoll] {name}: no Pelvis (and no humanoid Animator to find the Hips). No ragdoll.", this);
                return;
            }
            // The Ragdoll Wizard's setup on the visible bones (parents come before children; the pelvis first).
            Rigidbody[] authored = pelvis.GetComponentsInChildren<Rigidbody>(true);
            if (authored.Length < 2 || authored[0].transform != pelvis)
            {
                Debug.LogError($"[PlayerRagdoll] {name}: the body has no ragdoll. Run GameObject > 3D Object > Ragdoll on " +
                               "its bones (Pelvis = Hips).", this);
                return;
            }
            int layer = LayerMask.NameToLayer(ragdollLayer);
            if (layer < 0)
                Debug.LogError($"[PlayerRagdoll] {name}: there's no '{ragdollLayer}' layer. Add it in Tags and Layers; the " +
                               "physics bones stay on Default until then.", this);

            if (!BuildPhysicsSkeleton(authored, layer)) return;
            _fallenRot = new Quaternion[_bones.Length];
            _hipHeight = Mathf.Max(0f, pelvis.position.y - transform.position.y);
            _ready = true;
        }

        public override void OnNetworkSpawn()
        {
            if (!_ready) return;
            if (IsOwner && _player.Movement != null) _player.Movement.Landed += OnLanded;
            if (IsOwner) _lastSafePos = transform.position;
            if (!IsOwner) _knockdowns = _state.Value.Knockdowns;   // knockdowns before we joined aren't "missed"
            if (IsServer) _state.OnValueChanged += ServerOnStateChanged;
            // A late joiner whose player is already down catches up in the first LateTick (RemoteReconcile).
        }

        public override void OnNetworkDespawn()
        {
            if (!_ready) return;
            if (IsOwner && _player.Movement != null) _player.Movement.Landed -= OnLanded;
            if (IsServer) _state.OnValueChanged -= ServerOnStateChanged;
            PhysicsOff();   // leaving while down: no physics body left tumbling in the world
        }

        public override void OnDestroy()
        {
            DestroyPhysicsSkeleton();   // it's not under the player, so it doesn't go with it by itself
            base.OnDestroy();
        }

        // ============================================================
        // OWNER: TRIGGERS
        // ============================================================

        private void FixedUpdate()
        {
            if (!_ready || !IsSpawned) return;
            float dt = Time.fixedDeltaTime;

            if (!IsOwner) return;   // other machines don't simulate the ragdoll: they show the owner's pose

            switch (_phase)
            {
                case Phase.Up:
                    if (_pendingFall)
                    {
                        _pendingFall = false;
                        OwnerKnockDown(_pendingLaunch, transform.position, Vector3.zero);   // feet first, no push
                        break;
                    }
                    if (_player.Movement != null && _player.Movement.IsActive && !_player.IsSeated)
                    {
                        RememberSafePlace();
                        CheckVehicleHit();
                        CheckThrownFromDeck();
                    }
                    break;

                case Phase.Down:
                    if (ForcedUp()) break;   // seated, or out of the world (PlayerRagdoll.Safety.cs)
                    FollowBody();
                    _downTime += dt;
                    _stillTime = PhysPelvis.linearVelocity.magnitude < settleSpeed ? _stillTime + dt : 0f;
                    if (_downTime >= minDownTime && (_stillTime >= settleTime || _downTime >= maxDownTime))
                        OwnerGetUp();
                    break;
            }
        }

        private static readonly Collider[] Overlaps = new Collider[16];

        /// <summary>A vehicle (not the one we stand on) touching us, moving fast toward us.</summary>
        private void CheckVehicleHit()
        {
            KinematicCharacterMotor motor = _player.Motor;
            if (motor == null || motor.Capsule == null) return;

            Vector3 up = Vector3.up;
            Vector3 pos = motor.TransientPosition;
            float radius = motor.Capsule.radius + hitReach;
            Vector3 bottom = pos + up * motor.Capsule.radius;
            Vector3 top = pos + up * Mathf.Max(motor.Capsule.radius, motor.Capsule.height - motor.Capsule.radius);
            int vehicleMask = LayerMask.GetMask("Vehicle");
            if (vehicleMask == 0) return;

            int count = Physics.OverlapCapsuleNonAlloc(bottom, top, radius, Overlaps, vehicleMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Rigidbody body = Overlaps[i].attachedRigidbody;
                if (body == null || body == _player.Movement.Platform) continue;
                Vehicle vehicle = body.GetComponent<Vehicle>();
                if (vehicle == null) continue;

                Vector3 vehicleVel = VehicleVelocityAt(vehicle, pos);
                float speed = vehicleVel.magnitude;
                if (speed < vehicleHitSpeed) continue;

                // Away from the vehicle, flat; inside it, the way it's going.
                Vector3 away = pos - Overlaps[i].ClosestPoint(pos);
                away.y = 0f;
                if (away.sqrMagnitude < 1e-4f) away = Vector3.ProjectOnPlane(vehicleVel, up);
                away.Normalize();

                // Only if it's coming at us (not us walking into a fast truck's side as it passes away).
                if (Vector3.Dot(vehicleVel - motor.BaseVelocity, away) < vehicleHitSpeed * 0.5f) continue;

                Vector3 launch = vehicleVel * hitCarry + away * hitPushAway + up * (hitLift + speed * hitLiftPerSpeed);
                // Pushed where the vehicle touches us, the way it's going.
                OwnerKnockDown(launch, Overlaps[i].ClosestPoint(pos + up * motor.Capsule.height * 0.5f), vehicleVel);
                return;
            }
        }

        // Thrown from a deck: the platform's speed, from its synced state, and its recent peak
        private Vector3 _deckPeakVelocity;
        private float _deckPeakTime;
        private Rigidbody _deckWatched;

        /// <summary>The truck we're riding lost Throw Speed Drop within Throw Window: keep the speed it had.</summary>
        private void CheckThrownFromDeck()
        {
            Rigidbody platform = _player.Movement.Platform;
            Vehicle vehicle = platform != null ? platform.GetComponent<Vehicle>() : null;
            if (vehicle == null)
            {
                _deckWatched = null;
                return;
            }

            Vector3 velocity = vehicle.transform.forward * vehicle.State.ForwardSpeed;
            float now = Time.time;
            if (platform != _deckWatched || velocity.magnitude >= _deckPeakVelocity.magnitude || now - _deckPeakTime > throwWindow)
            {
                _deckWatched = platform;
                _deckPeakVelocity = velocity;
                _deckPeakTime = now;
                return;
            }

            if (_deckPeakVelocity.magnitude - velocity.magnitude >= throwSpeedDrop)
                // The truck stopped under our feet: they're held back, the rest carries on (pitches forward).
                OwnerKnockDown(_deckPeakVelocity + _player.Motor.BaseVelocity + Vector3.up * throwLift,
                               transform.position, velocity - _deckPeakVelocity);
        }

        /// <summary>From PlayerMovement: we landed falling this fast (m/s).</summary>
        private void OnLanded(float speed)
        {
            // This arrives in the middle of the controller's own update: switching it off there isn't safe.
            if (_phase == Phase.Up && speed >= fallSpeed && !_player.IsSeated)
            {
                _pendingFall = true;
                _pendingLaunch = _player.Motor.BaseVelocity;
            }
        }

        /// <summary>A vehicle's velocity at a point, from its synced speed and turn rate (the same on every machine).</summary>
        private static Vector3 VehicleVelocityAt(Vehicle vehicle, Vector3 point)
        {
            VehicleNetState state = vehicle.State;
            Transform t = vehicle.transform;
            Vector3 spin = Vector3.up * (state.YawRate * Mathf.Deg2Rad);
            Vector3 offset = point - t.position;
            offset.y = 0f;
            return t.forward * state.ForwardSpeed + Vector3.Cross(spin, offset);
        }

        // ============================================================
        // DOWN AND UP
        // ============================================================

        /// <summary>
        /// OWNER: go limp now, launched at this velocity, pushed at this point (world) by this velocity change
        /// (which sets the tumble). Ignored while already down or seated.
        /// </summary>
        public void OwnerKnockDown(Vector3 launch, Vector3 impactPoint, Vector3 push)
        {
            if (!_ready || !IsOwner || _phase != Phase.Up || _player.IsSeated) return;

            _launch = launch;
            _impactPoint = impactPoint;
            _push = push;
            _knockdowns++;                 // a new knockdown: other machines can tell it from the last one
            SetPhase(Phase.Down);
        }

        /// <summary>
        /// OWNER: put the controller back at the pelvis, on the ground, where it has room to stand (pushed out of
        /// walls and vehicles, or a free spot nearby), and start blending back. No room anywhere near: the last
        /// place we stood safely.
        /// </summary>
        private void OwnerGetUp()
        {
            Vector3 spot = GroundUnder(PhysPelvis.position);
            if (FindStandingSpot(spot, out Vector3 free))
            {
                _getUpPos = free;
            }
            else
            {
                Debug.LogWarning($"[PlayerRagdoll] {name}: no room to stand up near {spot}. Up at the last safe " +
                                 $"place, {_lastSafePos}.", this);
                _getUpPos = _lastSafePos;
                _snapGetUp = true;
            }
            SetPhase(Phase.GettingUp);
        }

        /// <summary>OWNER, every physics step while down: the root goes to the ground under the pelvis.</summary>
        private void FollowBody() => transform.position = GroundUnder(PhysPelvis.position);

        private static readonly RaycastHit[] GroundHits = new RaycastHit[8];

        /// <summary>The ground under a point (skipping our own colliders), or a standing hip height below it.</summary>
        private Vector3 GroundUnder(Vector3 point)
        {
            const float above = 0.5f, reach = 3f;
            int count = Physics.RaycastNonAlloc(point + Vector3.up * above, Vector3.down, GroundHits, above + reach,
                                                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            Vector3 ground = point + Vector3.down * _hipHeight;
            for (int i = 0; i < count; i++)
            {
                Transform hit = GroundHits[i].collider.transform;
                if (hit.IsChildOf(transform) || (_physRoot != null && hit.IsChildOf(_physRoot))) continue;   // us
                if (GroundHits[i].distance < best)
                {
                    best = GroundHits[i].distance;
                    ground = GroundHits[i].point;
                }
            }
            return ground;
        }

        // ============================================================
        // EVERY FRAME (PlayerRoot calls this, in its frame order)
        // ============================================================

        /// <summary>Per-frame presentation. PlayerRoot calls this, in its frame order.</summary>
        internal void LateTick()
        {
            if (!_ready) return;
            if (!IsOwner) RemoteReconcile();   // match the owner's phase (PlayerRagdoll.Net.cs)

            switch (_phase)
            {
                case Phase.Down:
                    if (IsOwner)
                    {
                        CopyPhysicsToBones();   // the visible body shows the physics one
                        OwnerSendPose();   // once per network tick (PlayerRagdoll.Pose.cs)
                    }
                    else
                    {
                        RemoteFollowPose(Time.deltaTime);
                    }

                    if (IsOwner && _player.Camera != null)
                        _player.Camera.SetThirdPerson(pelvis.position + Vector3.up * orbitHeight, orbitDistance, cut: true,
                                                      ignoreRoot: _physRoot);   // not our own limbs
                    break;

                case Phase.GettingUp:
                    // Pull the body from the fallen pose toward what the animation posed this frame. On the frame
                    // the phase started the animation may not have run yet (other machines switch here, in
                    // LateTick), so that frame shows the fallen pose exactly.
                    if (Time.frameCount != _phaseFrame)
                        _blend = Mathf.Min(1f, _blend + Time.deltaTime / blendTime);
                    float t = _blend * _blend * (3f - 2f * _blend);
                    for (int i = 1; i < _bones.Length; i++)   // 0 is the pelvis, placed below
                    {
                        Transform bone = _bones[i];
                        bone.localRotation = Quaternion.Slerp(_fallenRot[i], bone.localRotation, t);
                    }
                    pelvis.SetPositionAndRotation(Vector3.Lerp(_fallenPelvisPos, pelvis.position, t),
                                                  Quaternion.Slerp(_fallenPelvisRot, pelvis.rotation, t));

                    if (_blend >= 1f) SetPhase(Phase.Up);
                    break;
            }

            CheckInvariants();
        }
    }
}
