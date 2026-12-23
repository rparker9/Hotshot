using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// A berserk core of dark energy (Havoc's): loose in a room, it lashes out at everything around it. Each lash is a crack of
    /// dark lightning that throws one thing another way (Elements.ServerLash: its gravity goes that way until the next), and
    /// kicks the core the other way, so it jerks about and bounces off the walls. Then it collapses, and everything drops.
    ///
    /// The SERVER moves it and picks who's thrown where; the core has no collider and nothing can push it. The others see it
    /// through its NetworkTransform, are told of each lash (which body), and draw it between their own copies.
    /// HavocCore.Looks.cs shows it. Needs: a NetworkObject, a NetworkTransform, a Core Material and an Arc.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed partial class HavocCore : NetBehaviour
    {
        private const float Skin = 0.02f;         // m
        private const float LetGoReach = 1.3f;    // of Reach: how far something it already has can get
        private const float FirstLashes = 0.3f;   // s: spread over this, so they crack one after another
        private const float HoldSpare = 0.15f;    // s: a lash outlasts the wait for the next by this

        [Header("Lashing out")]
        [Tooltip("How long it rages. Higher = more crashes.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float duration = 2.5f;
        [Tooltip("How far it lashes. Walls block it.")]
        [Unit("m")][SerializeField, Min(0.5f)] private float reach = 6f;
        [Tooltip("The most things it throws at once, nearest first. Higher = more chaos, and more work for the server.")]
        [SerializeField, Min(1)] private int mostBodies = 12;
        [Tooltip("Shortest and longest time between lashes at one thing. Lower = more frantic.")]
        [Unit("s")][SerializeField] private Vector2 lashEvery = new(0.25f, 0.55f);

        [Header("Being thrown about itself")]
        [Tooltip("How hard each lash kicks it the other way.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float recoil = 4f;
        [Tooltip("The fastest it goes.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float topSpeed = 8f;
        [Tooltip("How far it strays before it's drawn back to where it broke loose.")]
        [Unit("m")][SerializeField, Min(0f)] private float stray = 2f;
        [Tooltip("How hard it's drawn back, per metre too far.")]
        [Unit("1/s²")][SerializeField, Min(0f)] private float drawnBack = 12f;

        private readonly NetworkVariable<bool> _ending = new(false);

        private static readonly List<Elements> Around = new();
        private static readonly List<Elements> Gone = new();
        private static RaycastHit[] _ahead = new RaycastHit[32];
        private readonly Dictionary<Elements, float> _lashDue = new();   // server: what it has, and when it lashes each next
        private Elements.Lighter _by;
        private Vector3 _home, _velocity;
        private float _left;

        /// <summary>SERVER: seconds left.</summary>
        public float Left => _left;
        /// <summary>SERVER: how many bodies it's throwing.</summary>
        public int Holding => _lashDue.Count;
        public float Reach => reach;
        /// <summary>Every machine: collapsing.</summary>
        public bool IsEnding => _ending.Value;

        /// <summary>SERVER, before it spawns: whose it is (damage credit).</summary>
        public void ServerSetOwner(in Elements.Lighter by) => _by = by;

        public override void OnNetworkSpawn()
        {
            BuildLooks();
            DebugSubjects.Add(this, new HavocDebugSubject(this));   // the debug overlay (F3)
            if (!IsServer) return;
            _left = duration;
            _home = transform.position;
            _velocity = Random.onUnitSphere * recoil;
        }

        public override void OnNetworkDespawn()
        {
            if (IsServer) LetGo();
        }

        // ============================================================
        // SERVER: LASHING OUT
        // ============================================================

        private void FixedUpdate()
        {
            if (!IsSpawned || !IsServer) return;
            _left -= Time.fixedDeltaTime;
            if (_left <= 0f)
            {
                NetworkObject.Despawn(true);
                return;
            }
            if (_left <= CollapseTime)
            {
                if (_ending.Value) return;
                _ending.Value = true;
                LetGo();
                return;
            }

            Catch();
            Around.Clear();
            Around.AddRange(_lashDue.Keys);
            foreach (Elements body in Around)
                if (Time.time >= _lashDue[body]) Lash(body);
        }

        /// <summary>Take hold of what's near, up to Most Bodies, and forget what's out of reach.</summary>
        private void Catch()
        {
            Vector3 at = transform.position;
            Gone.Clear();
            foreach (Elements body in _lashDue.Keys)
                if (body == null || !body.IsSpawned || body.IsInside || Vector3.Distance(body.Center, at) > reach * LetGoReach) Gone.Add(body);
            foreach (Elements body in Gone) _lashDue.Remove(body);   // its last lash wears off by itself
            if (_lashDue.Count >= mostBodies) return;

            Elements.Near(at, reach, Around);
            Around.Sort((a, b) => (a.Center - at).sqrMagnitude.CompareTo((b.Center - at).sqrMagnitude));
            foreach (Elements body in Around)
            {
                if (_lashDue.Count >= mostBodies) return;
                if (_lashDue.ContainsKey(body) || Elements.Blocked(at, body.Center)) continue;
                _lashDue.Add(body, Time.time + Random.Range(0f, FirstLashes));
            }
        }

        private void Lash(Elements body)
        {
            float wait = Random.Range(lashEvery.x, lashEvery.y);
            _lashDue[body] = Time.time + wait;
            if (Elements.Blocked(transform.position, body.Center)) return;   // behind a wall now: it drops if this goes on
            if (!body.ServerLash(wait + lashEvery.y + HoldSpare, _by, out Vector3 way)) return;
            _velocity = Vector3.ClampMagnitude(_velocity - way * recoil, topSpeed);
            LashClientsRpc(body.NetworkObjectId);
        }

        private void LetGo()
        {
            foreach (Elements body in _lashDue.Keys)
                if (body != null && body.IsSpawned) body.ServerCalm();
            _lashDue.Clear();
        }

        // ============================================================
        // SERVER: ITS OWN MOTION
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
            if (Ahead(at, way, distance + Skin, out RaycastHit hit))
            {
                at += way * Mathf.Max(0f, hit.distance - Skin);
                _velocity = Vector3.Reflect(_velocity, hit.normal);
            }
            else at += way * distance;
            transform.position = at;
        }

        /// <summary>The ground or a wall in its way. It goes through bodies.</summary>
        private static bool Ahead(Vector3 at, Vector3 way, float distance, out RaycastHit hit)
        {
            hit = default;
            int count;
            while ((count = Physics.SphereCastNonAlloc(at, Size, way, _ahead, distance, ~0, QueryTriggerInteraction.Ignore)) == _ahead.Length)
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
