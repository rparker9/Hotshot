using System;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// The Longinus's spear, from the moment it hits something (SkewerEffect; until then it's an ordinary projectile). Characters and
    /// props are run through and dragged off with it, up to a few in a row, and pinned to the first solid thing behind them. With
    /// nothing behind them it slows down and lets go. What can't be carried (a claimant's tentacle, or a big one) is nailed to what's right
    /// behind it; with nothing there it only sticks in. The vehicle counts as something solid: they're pinned to it and ride along, until
    /// it shakes them off.
    ///
    /// The SERVER flies it and holds them with joints (LonginusSpear.Carry.cs). What's sent is only what it's in and which way it
    /// points: while it carries, each machine draws it through its own copy of the first one it caught, so the two can't come apart
    /// however late the body is shown.
    /// Needs: a NetworkObject (no NetworkTransform), a kinematic Rigidbody with no gravity, no collider.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject), typeof(Rigidbody))]
    [DefaultExecutionOrder(105)]   // LateUpdate: after the bodies have moved
    public sealed partial class LonginusSpear : NetBehaviour
    {
        private const float CatchUp = 1.5f;   // times its speed: a client's, from the body to the wall it's pinned to

        [Header("Looks")]
        [Tooltip("The spear's mesh, a child pointing along +Z. It's moved forward as more are caught, so its tip stays ahead of them.")]
        [SerializeField] private Transform body;

        private struct Shown : INetworkSerializable, IEquatable<Shown>
        {
            public bool Carrying;
            public Vector3 Way;     // while carrying: it doesn't turn with what it's in
            public float Reach;     // m from the first one it caught to the last
            public StuckTo Place;

            public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
            {
                s.SerializeValue(ref Carrying);
                s.SerializeValue(ref Way);
                s.SerializeValue(ref Reach);
                s.SerializeNetworkSerializable(ref Place);
            }

            public bool Equals(Shown other) => Carrying == other.Carrying && Way == other.Way && Reach == other.Reach && Place.Equals(other.Place);
        }

        private readonly NetworkVariable<Shown> _shown = new();
        private Shown _now;          // server: what's sent
        private Rigidbody _rb;
        private Vector3 _bodyPlace;
        private bool _chasing;       // a client: it was carrying, and hasn't got to where it's stuck yet

        /// <summary>Every machine: still flying, with someone on it.</summary>
        public bool IsCarrying => _shown.Value.Carrying;
        /// <summary>Every machine: what it's in, or "the ground".</summary>
        public string In => _shown.Value.Place.Name;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _rb.isKinematic = true;
            _rb.useGravity = false;
            if (body != null) _bodyPlace = body.localPosition;
            else Debug.LogError($"[LonginusSpear] {name}: no Body, so the spear is invisible. Assign the child with its mesh on the prefab.", this);
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer) _shown.Value = _now;   // goes out with the spawn
            _rb.interpolation = IsServer ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;   // a client places it every frame
            LateUpdate();
            DebugSubjects.Add(this, new LonginusDebugSubject(this));   // the debug overlay (F3)
        }

        public override void OnNetworkDespawn()
        {
            if (IsServer) ReleaseAll();
        }

        private void LateUpdate()
        {
            if (!IsSpawned) return;
            Shown shown = _shown.Value;
            if (body != null) body.localPosition = _bodyPlace + Vector3.forward * shown.Reach;
            if (IsServer && !shown.Place.OnBody || IsServer && shown.Carrying) return;   // its Rigidbody has it
            if (!shown.Place.TryPlace(out Vector3 at, out Vector3 way)) return;          // gone: it stays where it was; the server ends it

            if (shown.Carrying)
            {
                _chasing = true;
                way = shown.Way;
            }
            else if (_chasing)
            {
                Vector3 next = Vector3.MoveTowards(transform.position, at, carrySpeed * CatchUp * Time.deltaTime);
                _chasing = next != at;
                at = next;
            }
            transform.SetPositionAndRotation(at, Quaternion.LookRotation(way));
        }

        private void OnValidate()
        {
            if (body == null) Debug.LogWarning($"[LonginusSpear] {name}: no Body, so it's invisible. Assign the child with its mesh.", this);
        }
    }
}
