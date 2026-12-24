using System;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// The Longinus's spear, from the moment it hits something (SkewerEffect; until then it's an ordinary projectile). Characters and
    /// props are run through and dragged off with it, up to a few in a row, and pinned to the first solid thing in the way.
    /// They weigh it down: it carries them in an arc, usually into the ground. What can't be carried (a claimant's tentacle, or a big one) is nailed to what's right
    /// behind it; with nothing there it only sticks in. The vehicle counts as something solid: they're pinned to it and ride along, until
    /// it shakes them off.
    ///
    /// The SERVER flies it and holds them with joints (LonginusSpear.Carry.cs). What's sent is only what it's in and how fast it
    /// set off, and each machine works out the arc from that, for which way it points: while it carries, each machine draws it through its own copy of the first one it caught, so the two can't come apart
    /// however late the body is shown.
    /// How it looks and sounds, worked out on each machine from that: LonginusSpear.Looks.cs.
    /// Needs: a NetworkObject (no NetworkTransform), a kinematic Rigidbody with no gravity, no collider.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject), typeof(Rigidbody))]
    [DefaultExecutionOrder(105)]   // LateUpdate: after the bodies have moved
    public sealed partial class LonginusSpear : NetBehaviour
    {
        private const float CatchUp = 1.5f;   // times its speed: a client's, from the body to the wall it's pinned to

        private struct Shown : INetworkSerializable, IEquatable<Shown>
        {
            public bool Carrying;
            public Vector3 Velocity;   // while carrying: at that time (At). The arc from there on isn't sent
            public float Reach;     // m from the first one it caught to the last
            public StuckTo Place;
            public byte Holds;      // how many are on it
            public bool Hard;       // it stopped in something solid (or the vehicle), not a body
            public float Surface;   // m from its place to the surface it's in
            public Vector3 Normal;  // out of that surface, as it hit
            public double At;       // server time: when this happened (someone who joins later doesn't see it happen again)

            public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
            {
                s.SerializeValue(ref Carrying);
                s.SerializeValue(ref Reach);
                s.SerializeNetworkSerializable(ref Place);
                s.SerializeValue(ref Holds);
                s.SerializeValue(ref At);
                if (Carrying)
                {
                    s.SerializeValue(ref Velocity);
                    return;
                }
                s.SerializeValue(ref Hard);
                s.SerializeValue(ref Surface);
                s.SerializeValue(ref Normal);
            }

            // Not the velocity or the time: those change all along the arc, and only go out with something else.
            public bool Equals(Shown other) => Carrying == other.Carrying && Reach == other.Reach && Place.Equals(other.Place) &&
                                                Holds == other.Holds && Hard == other.Hard && Surface == other.Surface && Normal == other.Normal;
        }

        private readonly NetworkVariable<Shown> _shown = new();
        private readonly NetworkVariable<double> _ends = new();   // server time it lets go, once it's stuck. Sent again only when it's shaken
        private Shown _now;          // server: what's sent
        private Rigidbody _rb;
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
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer)   // goes out with the spawn
            {
                Send();
                SendEnd();
            }
            _rb.interpolation = IsServer ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;   // a client places it every frame
            BeginLooks();
            LateUpdate();
            DebugSubjects.Add(this, new LonginusDebugSubject(this));   // the debug overlay (F3)
        }

        public override void OnNetworkDespawn()
        {
            EndLooks();
            if (IsServer) ReleaseAll();
        }

        private void LateUpdate()
        {
            if (!IsSpawned) return;
            Shown shown = _shown.Value;
            Place(shown);
            ShowLooks(shown);   // LonginusSpear.Looks.cs
        }

        private void Place(in Shown shown)
        {
            if (IsServer && !shown.Place.OnBody || IsServer && shown.Carrying) return;   // its Rigidbody has it
            if (!shown.Place.TryPlace(out Vector3 at, out Vector3 way)) return;          // gone: it stays where it was; the server ends it

            if (shown.Carrying)
            {
                _chasing = true;
                float since = Mathf.Max(0f, (float)(NetworkManager.ServerTime.Time - shown.At));
                Vector3 velocity = shown.Velocity + Vector3.down * (carryGravity * since);
                way = Turned(transform.forward, velocity, Time.deltaTime);
            }
            else if (_chasing)
            {
                Vector3 next = Vector3.MoveTowards(transform.position, at, carrySpeed * CatchUp * Time.deltaTime);
                _chasing = next != at;
                at = next;
            }
            transform.SetPositionAndRotation(at, Quaternion.LookRotation(way));
        }
    }
}
