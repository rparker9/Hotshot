using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Interaction
{
    /// <summary>
    /// An object a player can pick up (E), carry in front of them, drop (E) and throw (Q).
    /// SERVER-AUTHORITATIVE: while held, the server pushes it toward the holder's hold point and angle with
    /// physics, never kinematically. It keeps its real mass, so it shoves what it hits only as hard as its weight
    /// allows: a carried box bumps a vehicle, it can't launch it. Its pull is capped (Max Carry Accel), so a box
    /// pinned against a wall lags behind instead of forcing through.
    ///
    /// Every Rigidbody on or under it is a part you can grab (Interactable parts): one for a box, a limb each for a
    /// ragdoll, which is then carried by the limb you chose while the joints drag the rest.
    /// Clients keep the Rigidbodies kinematic; something must replicate them (a NetworkTransform per body).
    ///
    /// Requires: NetworkObject, and at least one Rigidbody + Collider on it or under it
    /// </summary>
    [RequireComponent(typeof(NetworkObject))]
    public sealed class Pickup : Interactable
    {
        [Header("Carry")]
        [Tooltip("How quickly the object catches up to the hold point (higher = snappier)")]
        [SerializeField] private float carryFollowSpeed = 20f;

        [Tooltip("Strongest pull toward the hold point (m/s², on top of holding it up against gravity). " +
                 "The push on anything it hits is this × its mass, so a light object can't move a heavy one.")]
        [SerializeField, Min(0f)] private float maxCarryAccel = 60f;

        [Tooltip("Strongest turn toward the carry angle (rad/s²)")]
        [SerializeField, Min(0f)] private float maxCarryAngularAccel = 200f;

        [Tooltip("Rotation while carried, relative to the holder's facing (degrees)")]
        [SerializeField] private Vector3 carryRotation = Vector3.zero;

        [Tooltip("Turn it to the carry angle while held. Off for ragdolls: a limb dragged by the hand shouldn't be twisted.")]
        [SerializeField] private bool alignWhileCarried = true;

        /// <summary>Who is holding this (ulong.MaxValue = nobody).</summary>
        public readonly NetworkVariable<ulong> HolderClientId = new(
            NoHolder, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public bool IsHeld => HolderClientId.Value != NoHolder;

        protected override string DefaultVerb => "Pick up";

        /// <summary>One part per body. A single body keeps the usual prompt point (Prompt Anchor).</summary>
        public override int PartCount => Mathf.Max(1, _bodies.Length);

        public override Vector3 PartPoint(int part) =>
            _bodies.Length > 1 && part >= 0 && part < _bodies.Length ? _bodies[part].worldCenterOfMass : PromptPoint;

        public override int PartOf(Collider collider)
        {
            Rigidbody rb = collider != null ? collider.attachedRigidbody : null;
            return rb != null ? System.Array.IndexOf(_bodies, rb) : -1;
        }

        private const ulong NoHolder = ulong.MaxValue;

        private Rigidbody[] _bodies;   // every body under this (one for a box, all the bones for a ragdoll)
        private Rigidbody _rb;         // the one being carried

        // Server-only
        private Vector3 _target;
        private float _holderYaw;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake()
        {
            _bodies = GetComponentsInChildren<Rigidbody>();
            if (_bodies.Length == 0)
                Debug.LogError($"[Pickup] {name}: no Rigidbody on it or under it, so it can't be carried.", this);
            _rb = _bodies.Length > 0 ? _bodies[0] : null;
        }

        public override void OnNetworkSpawn()
        {
            foreach (Rigidbody rb in _bodies) 
                rb.isKinematic = !IsServer;
        }

        private void FixedUpdate()
        {
            if (!IsServer || !IsHeld) return;

            float dt = Time.fixedDeltaTime;

            // Position: the velocity that would close the gap at carryFollowSpeed, reached with capped acceleration.
            Vector3 wantedVelocity = (_target - _rb.position) * carryFollowSpeed;
            Vector3 accel = Vector3.ClampMagnitude((wantedVelocity - _rb.linearVelocity) / dt, maxCarryAccel);
            Vector3 holdUp = _rb.useGravity ? -Physics.gravity : Vector3.zero;   // held up for free, outside the cap
            _rb.AddForce(accel + holdUp, ForceMode.Acceleration);

            if (!alignWhileCarried) return;

            // Rotation: the same idea for the carry angle.
            Quaternion targetRot = Quaternion.Euler(0f, _holderYaw, 0f) * Quaternion.Euler(carryRotation);
            (targetRot * Quaternion.Inverse(_rb.rotation)).ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 180f) angle -= 360f;
            Vector3 wantedSpin = float.IsFinite(axis.x) ? axis * (angle * Mathf.Deg2Rad * carryFollowSpeed) : Vector3.zero;
            Vector3 angularAccel = Vector3.ClampMagnitude((wantedSpin - _rb.angularVelocity) / dt, maxCarryAngularAccel);
            _rb.AddTorque(angularAccel, ForceMode.Acceleration);
        }

        // ============================================================
        // INTERACTABLE
        // ============================================================

        public override bool CanInteractLocal(IInteractor interactor) => !IsHeld;

        public override bool ServerCanInteract(IInteractor interactor, ulong clientId) => !IsHeld;

        protected override void OnServerInteract(IInteractor interactor, ulong clientId, int part)
        {
            interactor.ServerPickUp(this, part);
        }

        // ============================================================
        // SERVER API (used by the interactor holding this)
        // ============================================================

        /// <summary>Start being held by the given part (which body is carried).</summary>
        public bool ServerTryHold(ulong holderClientId, Vector3 target, float holderYaw, int part)
        {
            if (!RequireServer()) return false;
            if (IsHeld) return false;
            if (part < 0 || part >= _bodies.Length) return false;

            _rb = _bodies[part];

            HolderClientId.Value = holderClientId;
            _target = target;
            _holderYaw = holderYaw;
            _rb.WakeUp();
            return true;
        }

        /// <summary>Called repeatedly by the holder with where they want the object.</summary>
        public void ServerUpdateTarget(ulong holderClientId, Vector3 target, float holderYaw)
        {
            if (!RequireServer()) return;
            if (HolderClientId.Value != holderClientId) return;
            _target = target;
            _holderYaw = holderYaw;
        }

        public void ServerRelease()
        {
            if (!RequireServer()) return;

            HolderClientId.Value = NoHolder;
            _rb.WakeUp();   // keeps the velocity it was carried with, so a swing-and-drop tosses it
        }

        public void ServerThrow(ulong holderClientId, Vector3 impulse)
        {
            if (!RequireServer()) return;
            if (HolderClientId.Value != holderClientId) return;

            ServerRelease();
            _rb.AddForce(impulse, ForceMode.Impulse);
        }
    }
}
