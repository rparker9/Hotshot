using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>
    /// A Pressure Cooker's charge, stuck to whatever it hit: it rides along, swells and whitens, and explodes a fixed time after it stuck.
    /// Its explosion feeds the charges on the same body or close by, whoever planted them, so each in a string is bigger than the last.
    ///
    /// The SERVER spawns it where a shot lands (StickEffect), keeps the time and does the blast. What it's on is synced once (the body,
    /// which part, where on it), and each machine keeps it on its own copy of that. If that goes, it drops to the ground and carries on.
    /// StickyCharge.Looks.cs shows it. Needs: a NetworkObject (no NetworkTransform).
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed partial class StickyCharge : NetBehaviour
    {
        private const float FallReach = 200f;    // m below: how far it looks for ground
        private const float Heart = 0.05f;       // m off the surface: where it explodes from
        private const float LaunchShare = 0.5f;  // how much of its growth goes into the throw; damage and reach get all of it

        [Tooltip("How long after it sticks it explodes. Higher = more of them can be planted before the first goes.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float fuse = 1.5f;
        [Tooltip("Damage in the middle of an unfed one, falling to nothing at the edge.")]
        [SerializeField, Min(0f)] private float damage = 30f;
        [Tooltip("An unfed one's reach and throw.")]
        [SerializeField] private BlastEffect blast = new() { radius = 2.5f, launchSpeed = 7f, lift = 6f };

        [Header("Pressure")]
        [Tooltip("How much each explosion adds to the charges it feeds, as a share of an unfed one's reach and damage.")]
        [SerializeField, Range(0f, 1f)] private float growth = 0.2f;
        [Tooltip("The biggest one can get, times an unfed one.")]
        [SerializeField, Range(1f, 5f)] private float most = 2f;
        [Tooltip("An explosion feeds every charge this close, besides those on the same body.")]
        [Unit("m")][SerializeField, Min(0f)] private float feedRange = 2f;

        private static readonly List<StickyCharge> Live = new();   // server
        private static readonly BlastEffect Blast = new();         // server, one at a time

        private readonly NetworkVariable<StuckTo> _stuck = new();   // the server writes it; it faces out of the surface
        private readonly NetworkVariable<byte> _fed = new();       // how many explosions have fed it

        private StuckTo _start;        // server, until it spawns
        private ulong _attackerId;     // server
        private Transform _attacker;   // server
        private float _age, _fall;     // fall: m/s

        /// <summary>Every machine: how big its explosion will be, times an unfed one.</summary>
        public float Pressure => Mathf.Min(most, 1f + growth * _fed.Value);
        /// <summary>Every machine: seconds until it explodes (on a client, a little behind).</summary>
        public float Left => Mathf.Max(0f, fuse - _age);
        /// <summary>Every machine: its explosion's reach now (m).</summary>
        public float Reach => blast.radius * Pressure;
        /// <summary>Every machine: what it's on, or "the ground".</summary>
        public string On => _stuck.Value.Name;

        /// <summary>SERVER, before it spawns: stuck here.</summary>
        /// <param name="hit">What it hit, or null for the world.</param>
        public void ServerStick(Collider hit, Vector3 point, Vector3 normal, ulong attackerId, Transform attacker)
        {
            _attackerId = attackerId;
            _attacker = attacker;
            _start = StuckTo.To(hit, point, normal);
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer)
            {
                _stuck.Value = _start;   // goes out with the spawn
                Live.Add(this);
            }
            Ride();
            BeginLooks();
            DebugSubjects.Add(this, new StickyChargeDebugSubject(this));   // the debug overlay (F3)
        }

        public override void OnNetworkDespawn()
        {
            Live.Remove(this);
            EndLooks();
        }

        /// <summary>Late, once everything it could be on has moved.</summary>
        private void LateUpdate()
        {
            if (!IsSpawned) return;
            _age += Time.deltaTime;
            Stay();
            ShowLooks();
            if (IsServer && _age >= fuse) ServerExplode();
        }

        // ============================================================
        // STAYING ON
        // ============================================================

        private void Stay()
        {
            if (!_stuck.Value.OnBody) Settle();
            else if (!Ride() && IsServer) ServerDrop();   // a client keeps it where it was until it hears
        }

        /// <summary>To where it's stuck. False: what it was on is gone.</summary>
        private bool Ride()
        {
            if (!_stuck.Value.TryPlace(out Vector3 at, out Vector3 normal)) return false;
            transform.SetPositionAndRotation(at, Facing(normal));
            return true;
        }

        /// <summary>On the world: where it is, or falling there after it was dropped.</summary>
        private void Settle()
        {
            _stuck.Value.TryPlace(out Vector3 at, out Vector3 normal);
            if (transform.position == at) return;
            _fall += -Physics.gravity.y * Time.deltaTime;
            transform.position = Vector3.MoveTowards(transform.position, at, _fall * Time.deltaTime);
            if (transform.position == at) transform.rotation = Facing(normal);
        }

        /// <summary>SERVER: what it was on is gone: down to the ground below.</summary>
        private void ServerDrop()
        {
            Vector3 from = transform.position;
            bool ground = FieldSweep.Ground(from + Vector3.up * 0.1f, FallReach, out Vector3 to);
            _stuck.Value = StuckTo.InWorld(ground ? to : from + Vector3.down * FallReach, Vector3.up);
        }

        private static Quaternion Facing(Vector3 normal) =>
            normal.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(normal) : Quaternion.identity;

        // ============================================================
        // SERVER: EXPLODING
        // ============================================================

        /// <summary>Every machine: this one's explosion goes into that one: on the same body, or close by.</summary>
        private bool Feeds(StickyCharge other)
        {
            return _stuck.Value.SameBody(other._stuck.Value) ||
                   Vector3.Distance(other.transform.position, transform.position) <= feedRange;
        }

        private void ServerExplode()
        {
            Live.Remove(this);
            float size = Pressure, thrown = 1f + (size - 1f) * LaunchShare;
            Vector3 middle = transform.position + transform.forward * Heart;

            foreach (StickyCharge other in Live)
                if (Feeds(other) && other._fed.Value < byte.MaxValue) other._fed.Value++;

            Blast.radius = blast.radius * size;
            Blast.launchSpeed = blast.launchSpeed * thrown;
            Blast.lift = blast.lift * thrown;
            Blast.maxSpeed = blast.maxSpeed;
            Blast.ServerBlast(middle, damage * size, ~0, _attackerId, _attacker);
            NetworkObject.Despawn(true);   // each machine shows the explosion as it goes
        }

        // With domain reload off, statics survive between plays.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Live.Clear();
            Shown.Clear();
        }
    }
}
