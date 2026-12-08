using KinematicCharacterController;
using UnityEngine;
using Hotshot.Combat;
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
    /// Getting up: once the body has been down Min Down Time and has settled (or after Max Down Time), the
    /// controller is put back at the pelvis, on the ground, and the bones blend from where they fell back into
    /// the animation over Blend Time.
    ///
    /// While down: no input except looking, no damage, and the upright hitbox capsule follows the pelvis.
    /// Bone colliders are only on while the owner's body is limp (other machines never turn them on).
    /// Setup: run the Ragdoll Wizard on the body; add a "Ragdoll" physics layer (see the branch notes).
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
        private Rigidbody _pelvisBody;
        private Rigidbody[] _bodies = new Rigidbody[0];
        private Collider[] _colliders = new Collider[0];
        private Transform _hitbox;
        private Vector3 _hitboxLocalPos;
        private Quaternion _hitboxLocalRot;
        private float _hipHeight;          // hips above the root when standing (bind pose)
        private bool _ready;
        private bool _pendingFall;         // a hard landing, knocked down on the next physics step
        private Vector3 _pendingLaunch;

        private Phase _phase = Phase.Up;
        private float _downTime, _stillTime;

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
            _pelvisBody = pelvis.GetComponent<Rigidbody>();
            _bodies = pelvis.GetComponentsInChildren<Rigidbody>(true);
            _colliders = pelvis.GetComponentsInChildren<Collider>(true);
            if (_pelvisBody == null || _bodies.Length < 2)
            {
                Debug.LogError($"[PlayerRagdoll] {name}: the body has no ragdoll. Run GameObject > 3D Object > Ragdoll on " +
                               "its bones (Pelvis = Hips).", this);
                return;
            }

            int layer = LayerMask.NameToLayer(ragdollLayer);
            if (layer < 0)
                Debug.LogError($"[PlayerRagdoll] {name}: there's no '{ragdollLayer}' layer. Add it in Tags and Layers; the " +
                               "bones stay on their current layer until then.", this);

            foreach (Collider c in _colliders)
            {
                if (layer >= 0) c.gameObject.layer = layer;
                c.enabled = false;
            }
            foreach (Rigidbody body in _bodies)
            {
                body.isKinematic = true;
                body.interpolation = RigidbodyInterpolation.Interpolate;
            }
            _fallenRot = new Quaternion[_bodies.Length];

            _hipHeight = Mathf.Max(0f, pelvis.position.y - transform.position.y);

            Hitbox hitbox = GetComponentInChildren<Hitbox>(true);
            if (hitbox != null)
            {
                _hitbox = hitbox.transform;
                _hitboxLocalPos = _hitbox.localPosition;
                _hitboxLocalRot = _hitbox.localRotation;
            }
            _ready = true;
        }

        public override void OnNetworkSpawn()
        {
            if (!_ready) return;
            _state.OnValueChanged += OnStateChanged;
            if (IsOwner && _player.Movement != null) _player.Movement.Landed += OnLanded;
            if (!IsOwner) UnityEngine.Rendering.RenderPipelineManager.beginContextRendering += OnBeforeRender;

            // Joined while this player was already down.
            if (!IsOwner && _state.Value.Down) RemoteGoDown(_state.Value);
        }

        public override void OnNetworkDespawn()
        {
            if (!_ready) return;
            _state.OnValueChanged -= OnStateChanged;
            if (IsOwner && _player.Movement != null) _player.Movement.Landed -= OnLanded;
            UnityEngine.Rendering.RenderPipelineManager.beginContextRendering -= OnBeforeRender;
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
                        OwnerKnockDown(_pendingLaunch);
                        break;
                    }
                    if (_player.Movement != null && _player.Movement.IsActive && !_player.IsSeated)
                    {
                        CheckVehicleHit();
                        CheckThrownFromDeck();
                    }
                    break;

                case Phase.Down:
                    _downTime += dt;
                    _stillTime = _pelvisBody.linearVelocity.magnitude < settleSpeed ? _stillTime + dt : 0f;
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
                OwnerKnockDown(launch);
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
                OwnerKnockDown(_deckPeakVelocity + _player.Motor.BaseVelocity + Vector3.up * throwLift);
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

        /// <summary>OWNER: go limp now, launched at this velocity. Ignored while already down or seated.</summary>
        public void OwnerKnockDown(Vector3 launch)
        {
            if (!_ready || !IsOwner || _phase != Phase.Up || _player.IsSeated) return;

            _player.Movement.ForgetPlatform();       // our own launch velocity replaces the deck's momentum
            _player.Motor.BaseVelocity = Vector3.zero;
            _player.Motor.enabled = false;

            GoLimp(launch);
            OwnerSetDown();
        }

        /// <summary>OWNER: the bones take over from the animation, launched.</summary>
        private void GoLimp(Vector3 launch)
        {
            if (_animator != null) _animator.enabled = false;
            foreach (Collider c in _colliders) c.enabled = true;
            foreach (Rigidbody body in _bodies)
            {
                body.isKinematic = false;
                body.linearVelocity = launch;
                body.angularVelocity = Vector3.zero;
            }
            _phase = Phase.Down;
            _downTime = _stillTime = 0f;
        }

        /// <summary>OWNER: put the controller back at the pelvis, on the ground, and start blending back.</summary>
        private void OwnerGetUp()
        {
            Vector3 hips = pelvis.position;
            int ignore = (1 << gameObject.layer) | (_colliders.Length > 0 ? 1 << _colliders[0].gameObject.layer : 0);
            Vector3 ground = Physics.Raycast(hips + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 3f, ~ignore,
                                             QueryTriggerInteraction.Ignore)
                ? hit.point
                : hips + Vector3.down * 0.9f;

            BeginGetUp(() =>
            {
                _player.Motor.enabled = true;
                _player.Motor.SetPosition(ground);
                _player.Motor.BaseVelocity = Vector3.zero;
            });
            OwnerSetUp(ground);
        }

        /// <summary>Every machine: freeze the fallen pose, hand the body back to the animation, blend out.</summary>
        private void BeginGetUp(System.Action moveRoot)
        {
            for (int i = 0; i < _bodies.Length; i++) _fallenRot[i] = _bodies[i].transform.localRotation;
            _fallenPelvisPos = pelvis.position;
            _fallenPelvisRot = pelvis.rotation;

            foreach (Rigidbody body in _bodies) body.isKinematic = true;
            foreach (Collider c in _colliders) c.enabled = false;

            moveRoot?.Invoke();
            // The root just jumped to the body; without this the eyes (and your view, and reach on the server)
            // would ease across the gap from where the root was.
            if (_player.Sightline != null) _player.Sightline.SnapEyes();
            if (_animator != null) _animator.enabled = true;
            _phase = Phase.GettingUp;
            _blend = 0f;
        }

        // ============================================================
        // EVERY FRAME (PlayerRoot calls this, in its frame order)
        // ============================================================

        /// <summary>Per-frame presentation. PlayerRoot calls this, in its frame order.</summary>
        internal void LateTick()
        {
            if (!_ready) return;
            if (!IsOwner) RemoteHoldRoot();

            switch (_phase)
            {
                case Phase.Down:
                    if (IsOwner) OwnerSyncPose();
                    else RemoteFollowPose(Time.deltaTime);

                    // The upright hitbox stays with the body.
                    if (_hitbox != null)
                        _hitbox.SetPositionAndRotation(pelvis.position + Vector3.down * _hipHeight + transform.rotation * _hitboxLocalPos,
                                                       transform.rotation * _hitboxLocalRot);
                    if (IsOwner && _player.Camera != null)
                        _player.Camera.SetThirdPerson(pelvis.position + Vector3.up * orbitHeight, orbitDistance, cut: true);
                    break;

                case Phase.GettingUp:
                    // Straight back into your eyes on the ground: they rise with the body as it blends up.
                    if (_blend == 0f && IsOwner && _player.Camera != null) _player.Camera.ClearThirdPerson(cut: true);

                    // The animation has posed the body this frame; pull it from the fallen pose toward that.
                    _blend = Mathf.Min(1f, _blend + Time.deltaTime / blendTime);
                    float t = _blend * _blend * (3f - 2f * _blend);
                    for (int i = 0; i < _bodies.Length; i++)
                    {
                        Transform bone = _bodies[i].transform;
                        if (bone == pelvis) continue;
                        bone.localRotation = Quaternion.Slerp(_fallenRot[i], bone.localRotation, t);
                    }
                    pelvis.SetPositionAndRotation(Vector3.Lerp(_fallenPelvisPos, pelvis.position, t),
                                                  Quaternion.Slerp(_fallenPelvisRot, pelvis.rotation, t));

                    if (_blend >= 1f)
                    {
                        _phase = Phase.Up;
                        if (_hitbox != null) _hitbox.SetLocalPositionAndRotation(_hitboxLocalPos, _hitboxLocalRot);
                    }
                    break;
            }
        }
    }
}
