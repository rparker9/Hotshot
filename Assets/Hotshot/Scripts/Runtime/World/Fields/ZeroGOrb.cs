using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// A zero-g orb: a big bubble that drifts slowly the way it was fired and swallows what it touches, whatever it weighs.
    /// Each thing goes limp and hangs inside, slowly tumbling, carried along. Holding something, the orb climbs. The ground turns it
    /// along itself; a wall stops it, and it hovers there with its load. Then it flickers, bursts, and everything falls.
    ///
    /// The SERVER moves it (no collider: nothing can push it, shots go through) and carries bodies through IWorldBody alone, so it
    /// doesn't know a crate from a truck. It's let through the ground and walls all but its heart. Whoever fired it (or the
    /// vehicle they sit in) isn't caught until they've been outside it once. Fields don't add up (FieldClaims).
    /// The others see it through its NetworkTransform, and what it carries through their own sync. ZeroGOrb.Looks.cs shows it.
    /// Needs: a NetworkObject, a NetworkTransform, a Material, a Ring Material and a Mote Material.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed partial class ZeroGOrb : NetBehaviour
    {
        private const float Skin = 0.02f;         // m
        private const float Floor = 0.5f;         // a surface facing up at least this much is ground: it's turned along it
        private const float TumbleDelay = 0.7f;   // s inside before it gets its spin: off the ground by then
        private const float Outside = 0.3f;       // m past its edge: the shooter is out of it

        [Header("Orb")]
        [Tooltip("How big it is. Higher = catches more.")]
        [Unit("m")][SerializeField, Min(0.5f)] private float radius = 3f;
        [Tooltip("How long it takes to swell to that as it leaves the gun.")]
        [Unit("s")][SerializeField, Min(0.05f)] private float growTime = 0.7f;
        [Tooltip("How long it lasts. Higher = it carries things further, and higher.")]
        [Unit("s")][SerializeField, Min(0.5f)] private float duration = 6f;
        [Tooltip("The part of it that the ground and walls stop. The rest goes through them.")]
        [Unit("m")][SerializeField, Min(0.05f)] private float heart = 0.7f;

        [Header("Drifting")]
        [Tooltip("How fast it drifts. A walk is 3, a run 5.5.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float driftSpeed = 4f;
        [Tooltip("How fast it leaves the gun, slowing to Drift Speed as it swells. Higher = clear of the shooter sooner.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float launchSpeed = 12f;
        [Tooltip("How fast it climbs while it's holding something. Higher = a longer fall at the end.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float climbSpeed = 1f;

        [Header("Carrying")]
        [Tooltip("How quickly things take on its motion (per second). Higher = snatched up; lower = a softer start, and fast things " +
                 "fly through.")]
        [Unit("1/s")][SerializeField, Min(0.1f)] private float catchRate = 4f;
        [Tooltip("How far from the middle things hang at most, as a share of its size. Lower = bunched up in the middle.")]
        [SerializeField, Range(0f, 1f)] private float hang = 0.55f;
        [Tooltip("How fast things are drawn to where they hang, at most.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float gather = 4f;
        [Tooltip("How fast things slowly turn over inside (rad/s; 1 = a full turn in about 6 s).")]
        [Unit("rad/s")][SerializeField, Min(0f)] private float tumble = 0.6f;
        [Tooltip("How long things stay helpless once they're out, or it has burst. Higher = they can't save themselves on the way down.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float stunAfter = 1f;

        private struct Carried
        {
            public Vector3 Spot;   // where it hangs, from the middle
            public float Since;    // Time.time
            public bool Spun;
        }

        private readonly NetworkVariable<bool> _ending = new(false);
        private readonly NetworkVariable<Vector3> _wall = new();   // the way the wall that stopped it faces; zero = none has

        private static Collider[] _overlap = new Collider[128];
        private static readonly HashSet<IWorldBody> Touched = new();
        private Dictionary<IWorldBody, Carried> _inside = new(), _before = new();   // server
        private Vector3 _way, _velocity;   // server
        private Transform _shooter;        // server: not caught, until they've been outside
        private float _left, _age;
        private bool _blocked;             // server: a wall stopped it

        /// <summary>Every machine: how big it is now (m).</summary>
        public float Radius => radius * Mathf.SmoothStep(0.1f, 1f, _age / growTime);
        /// <summary>SERVER: seconds left.</summary>
        public float Left => _left;
        /// <summary>SERVER: how many bodies it carries.</summary>
        public int Holding => _inside.Count;
        /// <summary>SERVER: a wall stopped it.</summary>
        public bool IsBlocked => _blocked;
        /// <summary>Every machine: flickering, about to burst.</summary>
        public bool IsEnding => _ending.Value;

        /// <summary>SERVER, before it spawns: drift this way (length 1).</summary>
        /// <param name="shooter">Who fired it, or the vehicle they sit in: not caught as it leaves the gun. Null = nobody.</param>
        public void ServerDrift(Vector3 way, Transform shooter)
        {
            _way = way;
            _shooter = shooter;
        }

        public override void OnNetworkSpawn()
        {
            _left = duration;
            BuildLooks();
            DebugSubjects.Add(this, new ZeroGOrbDebugSubject(this));   // the debug overlay (F3)
        }

        // ============================================================
        // SERVER: DRIFTING
        // ============================================================

        /// <summary>Every frame, not every physics step, so it's smooth on the host: it isn't a Rigidbody.</summary>
        private void ServerMove(float dt)
        {
            float speed = Mathf.Lerp(launchSpeed, driftSpeed, Mathf.SmoothStep(0f, 1f, _age / growTime));
            Vector3 from = transform.position, at = from;
            if (!_blocked) at = Step(at, _way, speed * dt, turns: true);
            if (_inside.Count > 0) at = Step(at, Vector3.up, climbSpeed * dt, turns: false);
            transform.position = at;
            _velocity = dt > 0f ? (at - from) / dt : Vector3.zero;
        }

        /// <summary>One move, up to what's in the way. Ground turns it along itself for good; a wall stops it for good.</summary>
        private Vector3 Step(Vector3 at, Vector3 way, float distance, bool turns)
        {
            if (distance < 1e-5f) return at;
            if (!FieldSweep.World(at, heart, way, distance + Skin, out RaycastHit hit)) return at + way * distance;
            at += way * Mathf.Max(0f, hit.distance - Skin);
            if (!turns) return at;
            Vector3 along = Vector3.ProjectOnPlane(_way, hit.normal);
            if (hit.normal.y >= Floor && along.sqrMagnitude > 0.01f) _way = along.normalized;
            else
            {
                _blocked = true;
                _wall.Value = hit.normal;
            }
            return at;
        }

        // ============================================================
        // SERVER: CARRYING
        // ============================================================

        private void FixedUpdate()
        {
            if (!IsSpawned || !IsServer) return;
            _left -= Time.fixedDeltaTime;
            if (_left <= 0f)
            {
                NetworkObject.Despawn(true);   // everything in it falls, helpless a little longer (Stun After)
                return;
            }
            if (_left <= FlickerTime && !_ending.Value) _ending.Value = true;

            (_before, _inside) = (_inside, _before);
            _inside.Clear();
            Touched.Clear();

            // What it has already, wherever it hangs; then what it touches.
            Vector3 middle = transform.position;
            foreach (IWorldBody body in _before.Keys)
                if (body is Component there && there != null && Vector3.Distance(body.Center, middle) <= Radius * 1.5f) Carry(body);

            int count;
            while ((count = Physics.OverlapSphereNonAlloc(middle, Radius, _overlap, ~0, QueryTriggerInteraction.Ignore)) == _overlap.Length)
                _overlap = new Collider[_overlap.Length * 2];   // full: there may be more
            bool shooterTouched = false;
            for (int i = 0; i < count; i++)
            {
                IWorldBody body = WorldBodies.Of(_overlap[i]);
                if (body == null) continue;
                if (_shooter != null && body is Component one && one.transform == _shooter)
                {
                    shooterTouched = true;
                    continue;
                }
                Carry(body);
            }
            if (_shooter != null && !shooterTouched && _age >= growTime && Vector3.Distance(_shooter.position, middle) > Radius + Outside)
                _shooter = null;   // out of it: from now on they're like anyone else
        }

        private void Carry(IWorldBody body)
        {
            if (!Touched.Add(body) || body.IsInside) return;
            Vector3 middle = transform.position;
            bool had = _before.TryGetValue(body, out Carried carried);
            if (!had && Elements.Blocked(middle, body.Center)) return;   // on the other side of a wall
            if (!FieldClaims.Claim(body)) return;
            if (!had)
            {
                // Where it was as it was caught, but well inside, and not under the middle's feet.
                Vector3 spot = Vector3.ClampMagnitude(body.Center - middle, radius * hang);
                spot.y = Mathf.Max(spot.y, -0.35f * radius);
                carried = new Carried { Spot = spot, Since = Time.time };
            }

            body.ServerStun(stunAfter);
            Vector3 wanted = _velocity + Vector3.ClampMagnitude((middle + carried.Spot - body.Center) * 2f, gather);
            body.ServerPush((wanted - body.Velocity) * catchRate - Physics.gravity, body.Center, ForceMode.Acceleration);

            if (!carried.Spun && Time.time - carried.Since >= TumbleDelay)
            {
                carried.Spun = true;
                if (tumble > 0f) body.ServerSpin(Random.onUnitSphere * tumble);
            }
            _inside[body] = carried;
        }
    }
}
