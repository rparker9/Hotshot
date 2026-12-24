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
        private const byte NoPart = 255;         // on the body itself, not one of its hitboxes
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

        /// <summary>What it's on, as it's synced. The server writes it.</summary>
        private struct Stuck : INetworkSerializable, IEquatable<Stuck>
        {
            public bool OnBody;
            public NetworkObjectReference Body;
            public byte Part;          // which of its hitboxes, or NoPart
            public Vector3 Place;      // on that part, or in the world
            public Vector3 Normal;     // out of the surface, the same

            public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
            {
                s.SerializeValue(ref OnBody);
                if (OnBody)
                {
                    s.SerializeValue(ref Body);
                    s.SerializeValue(ref Part);
                    s.SerializeValue(ref Place);
                }
                else NetPosition.Serialize(s, ref Place);
                s.SerializeValue(ref Normal);
            }

            public bool Equals(Stuck other) => OnBody == other.OnBody && Body.Equals(other.Body) && Part == other.Part &&
                                               Place == other.Place && Normal == other.Normal;
        }

        private static readonly List<StickyCharge> Live = new();   // server
        private static readonly BlastEffect Blast = new();         // server, one at a time

        private readonly NetworkVariable<Stuck> _stuck = new();
        private readonly NetworkVariable<byte> _fed = new();       // how many explosions have fed it

        private Stuck _start;          // server, until it spawns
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
        public string On => _stuck.Value.OnBody && _stuck.Value.Body.TryGet(out NetworkObject body) ? body.name : "the ground";

        /// <summary>SERVER, before it spawns: stuck here.</summary>
        /// <param name="hit">What it hit, or null for the world.</param>
        public void ServerStick(Collider hit, Vector3 point, Vector3 normal, ulong attackerId, Transform attacker)
        {
            _attackerId = attackerId;
            _attacker = attacker;
            _start = new Stuck { Part = NoPart, Place = point, Normal = normal };
            if (hit == null) return;

            NetworkObject body = null;
            Transform on = null;
            if (hit.TryGetComponent(out Hitbox hitbox) && hitbox.Owner != null && hitbox.Index < NoPart)
            {
                body = hitbox.Owner.NetworkObject;
                on = hitbox.transform;
                _start.Part = (byte)hitbox.Index;
            }
            else if (WorldBodies.Of(hit) is Component thing && thing.TryGetComponent(out body)) on = body.transform;
            if (on == null || body == null || !body.IsSpawned) return;

            _start.OnBody = true;
            _start.Body = body;
            _start.Place = on.InverseTransformPoint(point);
            _start.Normal = on.InverseTransformDirection(normal);
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer)
            {
                _stuck.Value = _start;   // goes out with the spawn
                Live.Add(this);
            }
            Stuck stuck = _stuck.Value;
            if (!stuck.OnBody) transform.SetPositionAndRotation(stuck.Place, Facing(stuck.Normal));
            else Ride();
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

        /// <summary>With the part it's on. False: that's gone.</summary>
        private bool Ride()
        {
            Transform on = Holder();
            if (on == null) return false;
            Stuck stuck = _stuck.Value;
            transform.SetPositionAndRotation(on.TransformPoint(stuck.Place), Facing(on.TransformDirection(stuck.Normal)));
            return true;
        }

        private Transform Holder()
        {
            Stuck stuck = _stuck.Value;
            if (!stuck.Body.TryGet(out NetworkObject body) || body == null) return null;
            if (body.TryGetComponent(out Elements elements) && elements.IsGone) return null;   // exploded: hidden, not despawned yet
            if (stuck.Part == NoPart) return body.transform;
            return body.TryGetComponent(out Health health) && health.TryGetHitbox(stuck.Part, out Hitbox part) &&
                   part.gameObject.activeInHierarchy ? part.transform : null;   // off: a tentacle that was cut
        }

        /// <summary>On the world: where it is, or falling there after it was dropped.</summary>
        private void Settle()
        {
            Stuck stuck = _stuck.Value;
            if (transform.position == stuck.Place) return;
            _fall += -Physics.gravity.y * Time.deltaTime;
            transform.position = Vector3.MoveTowards(transform.position, stuck.Place, _fall * Time.deltaTime);
            if (transform.position == stuck.Place) transform.rotation = Facing(stuck.Normal);
        }

        /// <summary>SERVER: what it was on is gone: down to the ground below.</summary>
        private void ServerDrop()
        {
            Vector3 from = transform.position;
            bool ground = FieldSweep.Ground(from + Vector3.up * 0.1f, FallReach, out Vector3 to);
            _stuck.Value = new Stuck { Part = NoPart, Place = ground ? to : from + Vector3.down * FallReach, Normal = Vector3.up };
        }

        private static Quaternion Facing(Vector3 normal) =>
            normal.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(normal) : Quaternion.identity;

        // ============================================================
        // SERVER: EXPLODING
        // ============================================================

        /// <summary>Every machine: this one's explosion goes into that one: on the same body, or close by.</summary>
        private bool Feeds(StickyCharge other)
        {
            Stuck mine = _stuck.Value, its = other._stuck.Value;
            return (mine.OnBody && its.OnBody && its.Body.Equals(mine.Body)) ||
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
