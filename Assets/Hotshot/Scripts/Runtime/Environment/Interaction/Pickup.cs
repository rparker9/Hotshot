using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Interaction
{
    /// <summary>
    /// Something physical you can grab (E), carry, drop (E) and throw (Q): a crate, a dead claimant, a ragdoll.
    ///
    /// A grab holds a POINT on one of its dynamic bodies (where you pointed), not its centre: a body grabbed by the hand
    /// hangs from the hand. SERVER-AUTHORITATIVE: the server holds that point with a joint to an invisible hand that
    /// follows the holder's carry target. The joint's pull is capped by the holder's Strength (a force), so:
    ///  - light things sit firmly in your hands; heavy things can't be lifted and drag behind on the ground instead,
    ///    by physics, not by a mode;
    ///  - it's the same strength whichever body you hold (a hand or the hips);
    ///  - the load (how much of your strength it takes, 0..1) is synced so the holder slows down;
    ///  - the grip breaks if the point is stretched too far from the hand, or if you're maxed out and it won't budge
    ///    for a while (you can drag a body, you can't hold a car).
    ///
    /// What counts as grabbable is physical: any non-kinematic Rigidbody on or under it, on the server. Query-only
    /// bodies (a claimant's kinematic hitboxes) never are. Clients keep every body kinematic; something must replicate
    /// them (NetworkTransform, or the object's own sync).
    ///
    /// Requires: NetworkObject, and at least one dynamic Rigidbody + Collider on it or under it.
    /// </summary>
    [RequireComponent(typeof(NetworkObject))]
    public sealed class Pickup : Interactable
    {
        /// <summary>What the holder brings to a grab. Strength is theirs, not the object's.</summary>
        public struct Grip
        {
            /// <summary>Most force the hand can pull with (N), holding it up included.</summary>
            public float Strength;

            /// <summary>How firmly it follows the hand (Hz): higher is snappier. Critically damped, so it doesn't bounce.</summary>
            public float Firmness;

            /// <summary>Further than this (m) from the hand and the grip breaks.</summary>
            public float BreakDistance;

            /// <summary>Maxed out and not moving for this long (s) and the grip breaks.</summary>
            public float StrainTime;

            /// <summary>Fastest a throw can leave the hands (m/s): what light things get.</summary>
            public float ThrowSpeed;

            /// <summary>How long a throw pushes (s), at full Strength: heavy things get Strength × this ÷ their mass.</summary>
            public float ThrowPush;
        }

        [Header("Grab")]
        [Tooltip("How far (m) the server accepts the grab point from its own copy of the bodies. They can be a little " +
                 "apart on each machine, a ragdoll especially.")]
        [SerializeField, Min(0f)] private float grabTolerance = 0.75f;
        [Tooltip("How quickly it stops spinning while held (1/s). It isn't turned to any angle, only kept from spinning.")]
        [SerializeField, Min(0f)] private float spinDamping = 4f;

        /// <summary>Who is holding this (ulong.MaxValue = nobody).</summary>
        public readonly NetworkVariable<ulong> HolderClientId = new(
            NoHolder, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<byte> _load = new(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public bool IsHeld => HolderClientId.Value != NoHolder;

        /// <summary>How much of the holder's strength it takes right now, 0..1 (1 = maxed out). Every machine.</summary>
        public float Load => _load.Value / 255f;

        protected override string DefaultVerb => "Pick up";

        private const ulong NoHolder = ulong.MaxValue;
        private const float StuckSpeed = 0.3f;     // m/s: slower than this while maxed out = it won't budge
        private const float StuckStretch = 0.3f;   // m: and this far behind the hand
        private const float MaxExtrapolate = 0.1f; // s: how far ahead the hand is guessed between target updates

        // Server-only
        private Rigidbody _body;                   // the body held
        private Vector3 _localPoint;               // where on it, in its own space
        private Grip _grip;
        private Rigidbody _hand;                   // the invisible hand (kinematic) the joint pulls toward
        private ConfigurableJoint _joint;
        private Vector3 _target, _targetVelocity;
        private float _targetTime, _strained;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        public override void OnNetworkSpawn()
        {
            // Only the server simulates; clients just display it where the server has it.
            if (IsServer) return;
            foreach (Rigidbody rb in GetComponentsInChildren<Rigidbody>()) rb.isKinematic = true;
        }

        public override void OnNetworkDespawn()
        {
            if (IsServer && IsHeld) ServerRelease();
        }

        public override void OnDestroy()
        {
            DestroyHand();
            base.OnDestroy();
        }

        private void FixedUpdate()
        {
            if (!IsServer || !IsHeld) return;
            if (_body == null || _joint == null)
            {
                ServerRelease();   // the body went (eaten, despawned)
                return;
            }

            // The hand: where the holder wants it, guessed ahead between their updates, so it doesn't trail.
            float ahead = Mathf.Min(Time.time - _targetTime, MaxExtrapolate);
            _hand.MovePosition(_target + _targetVelocity * ahead);

            Vector3 point = _body.transform.TransformPoint(_localPoint);
            float stretch = Vector3.Distance(point, _hand.position);
            float load = Mathf.Clamp01(_joint.currentForce.magnitude / _grip.Strength);
            byte packed = (byte)Mathf.RoundToInt(load * 255f);
            if (packed != _load.Value) _load.Value = packed;

            // Spin: damped, never steered.
            _body.AddTorque(-_body.angularVelocity * spinDamping, ForceMode.Acceleration);

            // Breaking the grip: stretched too far, or maxed out and going nowhere for too long.
            bool stuck = load > 0.97f && stretch > StuckStretch && _body.GetPointVelocity(point).magnitude < StuckSpeed;
            _strained = stuck ? _strained + Time.fixedDeltaTime : 0f;
            if (stretch > _grip.BreakDistance || _strained > _grip.StrainTime) ServerRelease();
        }

        // ============================================================
        // INTERACTABLE
        // ============================================================

        public override bool CanInteractLocal(IInteractor interactor) => !IsHeld;

        public override bool ServerCanInteract(IInteractor interactor, ulong clientId) => !IsHeld;

        /// <summary>Grabbed where you pointed, not at its prompt point.</summary>
        public override Vector3 PointFor(Vector3 aimedAt) => aimedAt;

        /// <summary>The nearest point on one of its dynamic bodies, within Grab Tolerance of what the client claimed.</summary>
        public override bool ServerResolvePoint(Vector3 claimed, out Vector3 point)
        {
            return ServerNearestBody(claimed, out point) != null;
        }

        protected override void OnServerInteract(IInteractor interactor, ulong clientId, Vector3 point)
        {
            interactor.ServerPickUp(this, point);
        }

        // ============================================================
        // SERVER API (used by the interactor holding this)
        // ============================================================

        /// <summary>Start being held at a point (on one of its dynamic bodies), with the holder's grip.</summary>
        public bool ServerTryHold(ulong holderClientId, Vector3 target, Vector3 point, Grip grip)
        {
            if (!RequireServer()) return false;
            if (IsHeld) return false;
            if (grip.Strength <= 0f)
            {
                Debug.LogError($"[Pickup] {name}: grabbed with no strength. Not held.", this);
                return false;
            }
            _body = ServerNearestBody(point, out point);
            if (_body == null) return false;

            _grip = grip;
            _localPoint = _body.transform.InverseTransformPoint(point);
            _target = target;
            _targetVelocity = Vector3.zero;
            _targetTime = Time.time;
            _strained = 0f;
            MakeJoint(point);

            HolderClientId.Value = holderClientId;
            _body.WakeUp();
            return true;
        }

        /// <summary>Called repeatedly by the holder with where they want it.</summary>
        public void ServerUpdateTarget(ulong holderClientId, Vector3 target)
        {
            if (!RequireServer()) return;
            if (HolderClientId.Value != holderClientId) return;

            float dt = Time.time - _targetTime;
            if (dt > 1e-3f)
            {
                Vector3 velocity = (target - _target) / dt;
                if (velocity.sqrMagnitude > 50f * 50f) velocity = Vector3.zero;   // a jump (teleport, seat): not motion
                _targetVelocity = Vector3.Lerp(_targetVelocity, velocity, 0.5f);
            }
            _target = target;
            _targetTime = Time.time;
        }

        public void ServerRelease()
        {
            if (!RequireServer()) return;

            HolderClientId.Value = NoHolder;
            _load.Value = 0;
            DestroyHand();
            if (_body != null) _body.WakeUp();   // keeps the velocity it was carried with, so a swing-and-drop tosses it
            _body = null;
        }

        /// <summary>Throw it along a direction: as fast as the arm allows, or as the holder's strength can push it.</summary>
        public void ServerThrow(ulong holderClientId, Vector3 direction)
        {
            if (!RequireServer()) return;
            if (HolderClientId.Value != holderClientId) return;

            Grip grip = _grip;
            ServerRelease();

            float mass = DynamicMass();
            if (mass <= 0f) return;

            float speed = Mathf.Min(grip.ThrowSpeed, grip.Strength * grip.ThrowPush / mass);
            Vector3 push = direction.normalized * speed;
            foreach (Rigidbody rb in GetComponentsInChildren<Rigidbody>())
                if (!rb.isKinematic) rb.AddForce(push, ForceMode.VelocityChange);
        }

        // ============================================================
        // HELPERS (server)
        // ============================================================

        /// <summary>
        /// The dynamic body whose collider is nearest the point, within Grab Tolerance, and the nearest point on it.
        /// Kinematic bodies (hitboxes, anything driven by code) aren't physical, so they're never grabbed.
        /// </summary>
        private Rigidbody ServerNearestBody(Vector3 near, out Vector3 point)
        {
            point = near;
            Rigidbody best = null;
            float bestSq = grabTolerance * grabTolerance;
            foreach (Collider c in GetComponentsInChildren<Collider>())
            {
                if (!c.enabled || c.isTrigger) continue;
                Rigidbody rb = c.attachedRigidbody;
                if (rb == null || rb.isKinematic) continue;
                Vector3 on = c.ClosestPoint(near);
                float sq = (on - near).sqrMagnitude;
                if (sq > bestSq) continue;
                bestSq = sq;
                best = rb;
                point = on;
            }
            return best;
        }

        /// <summary>
        /// The grip: a joint from the held point to a kinematic hand. Its drive is critically damped at the grip's
        /// Firmness for everything it's attached to (the whole ragdoll, not just the limb), and can't pull harder
        /// than the grip's Strength. The damper works on the hand's own motion, so it keeps up with a walking holder.
        /// </summary>
        private void MakeJoint(Vector3 point)
        {
            DestroyHand();
            var hand = new GameObject($"{name} (hand)");
            hand.transform.position = point;
            _hand = hand.AddComponent<Rigidbody>();
            _hand.isKinematic = true;

            float mass = DynamicMass();   // all of it that moves with the held body
            float w = 2f * Mathf.PI * Mathf.Max(_grip.Firmness, 0.1f);

            var drive = new JointDrive
            {
                positionSpring = mass * w * w,
                positionDamper = mass * 2f * w,
                maximumForce = _grip.Strength,
            };

            _joint = _body.gameObject.AddComponent<ConfigurableJoint>();
            _joint.connectedBody = _hand;
            _joint.autoConfigureConnectedAnchor = false;
            _joint.anchor = _localPoint;
            _joint.connectedAnchor = Vector3.zero;
            _joint.xMotion = _joint.yMotion = _joint.zMotion = ConfigurableJointMotion.Free;
            _joint.angularXMotion = _joint.angularYMotion = _joint.angularZMotion = ConfigurableJointMotion.Free;
            _joint.xDrive = _joint.yDrive = _joint.zDrive = drive;
            _joint.enableCollision = false;
        }

        /// <summary>The mass of every dynamic body on or under it (kg): what moves when it's carried or thrown.</summary>
        private float DynamicMass()
        {
            float mass = 0f;
            foreach (Rigidbody rb in GetComponentsInChildren<Rigidbody>())
                if (!rb.isKinematic) mass += rb.mass;
            return mass;
        }

        private void DestroyHand()
        {
            if (_joint != null) Destroy(_joint);
            if (_hand != null) Destroy(_hand.gameObject);
            _joint = null;
            _hand = null;
        }
    }
}