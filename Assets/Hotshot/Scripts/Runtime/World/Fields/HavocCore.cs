using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// A berserk core of dark energy (Havoc's). Each lash is a crack of dark lightning that throws one thing another way
    /// (Elements.ServerLash). Two ways it goes:
    ///   - Fired from the gun (ServerFly, HavocCore.Flight.cs): straight ahead, leaving everything it passed tumbling behind it.
    ///   - Loose (ServerThrash; held too long, or spawn havoc): it thrashes about where it is. Each lash kicks it the other way, so
    ///     it jerks about and bounces off the walls. Then it collapses, and everything drops.
    ///
    /// The SERVER moves it and picks who's thrown where; the core has no collider and nothing can push it. The others are told of
    /// each lash (which body), and draw it between their own copies. HavocCore.Looks.cs shows it. The shot's charge sets its
    /// size, reach, time and how much it throws.
    /// Needs: a NetworkObject, a NetworkTransform and a DarkCoreLook.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject), typeof(DarkCoreLook))]
    public sealed partial class HavocCore : NetBehaviour
    {
        private const float Skin = 0.02f;         // m
        private const float LetGoReach = 1.3f;    // of Reach: how far something it already has can get
        private const float FirstLashes = 0.3f;   // s: spread over this, so they crack one after another
        private const float HoldSpare = 0.15f;    // s: a lash outlasts the wait for the next by this

        [Header("Loose: lashing out (at full charge)")]
        [Tooltip("How long it rages. Higher = more crashes.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float duration = 2.5f;
        [Tooltip("How far it lashes. Walls block it.")]
        [Unit("m")][SerializeField, Min(0.5f)] private float reach = 6f;
        [Tooltip("The most things it throws, nearest first: at once when loose, in all when it flies. Higher = more chaos, and more work for the server.")]
        [SerializeField, Min(1)] private int mostBodies = 12;
        [Tooltip("Shortest and longest time between lashes at one thing. Lower = more frantic.")]
        [Unit("s")][SerializeField] private Vector2 lashEvery = new(0.25f, 0.55f);

        [Header("Loose: lashing out (from a tap)")]
        [Tooltip("How long it rages from a tap. In between, it goes by the charge.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float tapDuration = 1f;
        [Tooltip("How far it lashes from a tap.")]
        [Unit("m")][SerializeField, Min(0.5f)] private float tapReach = 3f;
        [Tooltip("The most things it throws from a tap.")]
        [SerializeField, Min(1)] private int tapBodies = 2;

        [Header("Loose: being thrown about itself")]
        [Tooltip("How hard each lash kicks it the other way.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float recoil = 4f;
        [Tooltip("The fastest it goes.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float topSpeed = 8f;
        [Tooltip("How far it strays before it's drawn back to where it broke loose.")]
        [Unit("m")][SerializeField, Min(0f)] private float stray = 2f;
        [Tooltip("How hard it's drawn back, per metre too far.")]
        [Unit("1/s²")][SerializeField, Min(0f)] private float drawnBack = 12f;

        private readonly NetworkVariable<bool> _ending = new(false);
        private readonly NetworkVariable<float> _charge = new(1f);
        private readonly NetworkVariable<Vector3> _way = new(Vector3.zero);      // the way it flies; zero = loose
        private readonly NetworkVariable<Vector3> _muzzle = new(Vector3.zero);   // from where it starts to the muzzle it seems to come from

        private static readonly List<Elements> Around = new();
        private static readonly List<Elements> Gone = new();
        private static RaycastHit[] _ahead = new RaycastHit[32];
        private readonly Dictionary<Elements, float> _lashDue = new();   // server: what it has, and when it lashes each next
        private Elements.Lighter _by;
        private Vector3 _home, _velocity, _away, _startWay, _startMuzzle;
        private float _left, _startCharge = 1f;
        private Elements _holder;   // it went off in their hands: it doesn't let go of them

        /// <summary>SERVER: seconds left (loose, or collapsing).</summary>
        public float Left => _left;
        /// <summary>SERVER: how many bodies it's throwing.</summary>
        public int Holding => _lashDue.Count;
        /// <summary>Every machine: 0 (from a tap) to 1.</summary>
        public float Charge => _charge.Value;
        public float Reach => Flies ? Mathf.Lerp(flyReach.x, flyReach.y, Charge) : Mathf.Lerp(tapReach, reach, Charge);
        private int MostBodies => Mathf.RoundToInt(Mathf.Lerp(tapBodies, mostBodies, Charge));
        /// <summary>Every machine: collapsing.</summary>
        public bool IsEnding => _ending.Value;

        /// <summary>SERVER, before it spawns: thrash about where it is. What it does if nothing else is asked.</summary>
        /// <param name="by">Whose it is (damage credit).</param>
        /// <param name="charge">0 (a tap) to 1.</param>
        /// <param name="away">The way it starts off: away from what it hit. Zero = any way.</param>
        /// <param name="holder">It went off in their hands: they're thrown until it's over, wherever they end up. Null = nobody's.</param>
        public void ServerThrash(in Elements.Lighter by, float charge = 1f, Vector3 away = default, Elements holder = null)
        {
            _by = by;
            _startCharge = Mathf.Clamp01(charge);
            _away = away;
            _holder = holder;
        }

        public override void OnNetworkSpawn()
        {
            _look = GetComponent<DarkCoreLook>();
            if (IsServer)   // here, so it's in the spawn message
            {
                _charge.Value = _startCharge;
                _way.Value = _startWay;
                _muzzle.Value = _startMuzzle;
            }
            _look.ShowCharge(Charge, 0f);
            DebugSubjects.Add(this, new HavocDebugSubject(this));   // the debug overlay (F3)
            if (Flies) BeginFlight();
            if (!IsServer || Flies) return;
            _left = Mathf.Lerp(tapDuration, duration, Charge);
            _home = transform.position;
            _velocity = (_away + Random.onUnitSphere * 0.7f).normalized * recoil;
            if (_holder != null) _lashDue.Add(_holder, Time.time);
        }

        public override void OnNetworkDespawn()
        {
            if (IsServer && !_ending.Value && !Flies) LetGo();
        }

        // ============================================================
        // SERVER: LASHING OUT
        // ============================================================

        private void FixedUpdate()
        {
            if (!IsSpawned || !IsServer) return;
            if (_ending.Value)
            {
                _left -= Time.fixedDeltaTime;
                if (_left <= 0f) NetworkObject.Despawn(true);
                return;
            }
            if (Flies)
            {
                Sweep();
                return;
            }

            _left -= Time.fixedDeltaTime;
            if (_left <= CollapseTime)
            {
                LetGo();
                Collapse();
                return;
            }
            Catch();
            LashDue(all: false);
        }

        private void Collapse()
        {
            _ending.Value = true;
            _left = CollapseTime;
            _lashDue.Clear();
        }

        /// <summary>Everything it has whose time has come, or all of it.</summary>
        private void LashDue(bool all)
        {
            Around.Clear();
            Around.AddRange(_lashDue.Keys);
            foreach (Elements body in Around)
                if (all || Time.time >= _lashDue[body]) Lash(body);
        }

        /// <summary>Take hold of what's near, up to the most it throws, and forget what's out of reach.</summary>
        private void Catch()
        {
            Vector3 at = transform.position;
            float far = Reach * LetGoReach;
            int most = MostBodies;
            Gone.Clear();
            foreach (Elements body in _lashDue.Keys)
                if (body == null || !body.IsSpawned || body.IsInside ||
                    (body != _holder && Vector3.Distance(body.Center, at) > far)) Gone.Add(body);
            foreach (Elements body in Gone) _lashDue.Remove(body);   // its last lash wears off by itself
            if (!Flies && _lashDue.Count >= most) return;

            Elements.Near(at, Reach, Around);
            Around.Sort((a, b) => (a.Center - at).sqrMagnitude.CompareTo((b.Center - at).sqrMagnitude));
            foreach (Elements body in Around)
            {
                if (!Flies && _lashDue.Count >= most) return;
                if (_lashDue.ContainsKey(body) || (Flies && !MayThrow(body)) || Elements.Blocked(at, body.Center)) continue;
                if (Flies) _thrown.Add(body);
                _lashDue.Add(body, Time.time + Random.Range(0f, Flies ? FirstLash : FirstLashes));
            }
        }

        private void Lash(Elements body)
        {
            float wait = Random.Range(lashEvery.x, lashEvery.y);
            _lashDue[body] = Time.time + wait;
            if (body != _holder && Elements.Blocked(transform.position, body.Center)) return;   // behind a wall now: it drops if this goes on
            float holds = Flies ? Mathf.Lerp(wake.x, wake.y, Charge) : wait + lashEvery.y + HoldSpare;
            if (!body.ServerLash(holds, _by, out Vector3 way, keepsTurning: Flies)) return;
            if (!Flies) _velocity = Vector3.ClampMagnitude(_velocity - way * recoil, topSpeed);
            LashClientsRpc(body.NetworkObjectId);
        }

        private void LetGo()
        {
            foreach (Elements body in _lashDue.Keys)
                if (body != null && body.IsSpawned) body.ServerCalm();
            _lashDue.Clear();
        }

        // ============================================================
        // SERVER: ITS OWN MOTION, LOOSE
        // ============================================================

        /// <summary>Every frame, not every physics step, so it's smooth on the host: it isn't a Rigidbody.</summary>
        private void ServerMove(float dt)
        {
            Vector3 at = transform.position, off = _home - at;
            float over = off.magnitude - stray;
            if (over > 0f) _velocity += off.normalized * (over * drawnBack * dt);
            _velocity = Vector3.ClampMagnitude(_velocity, topSpeed);

            float distance = _velocity.magnitude * dt;
            if (distance < 1e-5f) return;
            Vector3 way = _velocity.normalized;
            if (Ahead(at, _look.Radius, way, distance + Skin, out RaycastHit hit))
            {
                at += way * Mathf.Max(0f, hit.distance - Skin);
                _velocity = Vector3.Reflect(_velocity, hit.normal);
            }
            else at += way * distance;
            transform.position = at;
        }

        /// <summary>The ground or a wall in its way. It goes through bodies.</summary>
        private static bool Ahead(Vector3 at, float radius, Vector3 way, float distance, out RaycastHit hit)
        {
            hit = default;
            int count;
            while ((count = Physics.SphereCastNonAlloc(at, radius, way, _ahead, distance, ~0, QueryTriggerInteraction.Ignore)) == _ahead.Length)
                _ahead = new RaycastHit[_ahead.Length * 2];
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                if (_ahead[i].distance <= 0f || (found && _ahead[i].distance >= hit.distance)) continue;   // 0: it's in it already
                if (WorldBodies.Of(_ahead[i].collider) != null) continue;
                hit = _ahead[i];
                found = true;
            }
            return found;
        }
    }
}
