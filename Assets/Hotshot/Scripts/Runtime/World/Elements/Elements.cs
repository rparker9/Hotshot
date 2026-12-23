using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// What the elements do to one body: beside the IWorldBody of a prop, the vehicle, a claimant, a character. What it's
    /// made of (metal) is set here; what's happening to it (wet, shocked) is worked out on the SERVER and synced.
    ///   - Wet: from water (WaterZone) or ServerWet. Dries by itself.
    ///   - Charge: arcs add to it (ServerCharge) and it drains away. Full: the body is stunned (IWorldBody.ServerStun), then
    ///     can't be charged for a while, so a fast gun can't hold anyone down.
    /// Damage isn't here: whatever makes the arc deals it (Combat's ArcStrike). Someone seated in a vehicle is out of reach.
    /// Elements.Looks.cs shows it.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class Elements : NetBehaviour
    {
        [Flags]
        private enum State : byte { Wet = 1, Shocked = 2 }

        private const float WaterCheck = 0.25f;   // s between looks for water
        private const float WaterDepth = 0.1f;    // m it has to be in to get wet

        [Tooltip("The rules and effects every body shares: Data/World/Elements.")]
        [SerializeField] private ElementSettings settings;
        [Tooltip("Made of metal: arcs reach it from further off, and prefer it.")]
        [SerializeField] private bool metal = false;
        [Tooltip("How much charge stuns it. Higher = harder to stun. A person is 100.")]
        [SerializeField, Min(1f)] private float chargeToStun = 100f;

        private readonly NetworkVariable<byte> _state = new(0);   // the server writes

        private static readonly HashSet<string> Reported = new();

        private IWorldBody _body;
        private float _wetUntil, _shockedUntil, _restUntil, _waterDue;   // server, Time.time
        private float _charge, _chargedAt;

        public ElementSettings Settings => settings;
        public bool IsMetal => metal;
        /// <summary>Every machine.</summary>
        public bool IsWet => Has(State.Wet);
        /// <summary>Every machine: stunned by electricity right now.</summary>
        public bool IsShocked => Has(State.Shocked);
        /// <summary>Electricity goes further to reach it.</summary>
        public bool Conducts => metal || IsWet;
        /// <summary>Inside a vehicle: nothing here reaches it.</summary>
        public bool IsInside => _body.IsInside;
        public Vector3 Center => _body.Center;

        /// <summary>SERVER: charge now, after draining.</summary>
        public float Charge => Mathf.Max(0f, _charge - settings.chargeDrain * (Time.time - _chargedAt));

        private bool Has(State state) => ((State)_state.Value & state) != 0;

        private void Awake()
        {
            _body = GetComponent<IWorldBody>();
            if (_body == null)
                Debug.LogError($"[Elements] {name}: no IWorldBody beside it (a PropBody, for a prop). Move it to the object that has one.", this);
            if (settings == null)
                Debug.LogError($"[Elements] {name}: no Settings, so no element affects it. Assign Data/World/Elements on its prefab.", this);
            if (_body == null || settings == null) enabled = false;
        }

        public override void OnNetworkSpawn()
        {
            if (enabled && _body is PropBody) DebugSubjects.Add(this, new ElementsDebugSubject(this));   // the others show it on their own sheet
        }

        /// <summary>The Elements of the body this collider is part of; null for the ground and walls. A body without one says so once.</summary>
        public static Elements Of(Collider collider)
        {
            if (WorldBodies.Of(collider) is not Component body) return null;
            if (body.TryGetComponent(out Elements elements)) return elements.enabled ? elements : null;
            if (Reported.Add(body.name))
                Debug.LogError($"[Elements] {body.name}: a body with no Elements, so nothing can wet or shock it. Add one beside its " +
                               $"{body.GetType().Name}.", body);
            return null;
        }

        // ============================================================
        // SERVER
        // ============================================================

        /// <summary>SERVER: wet for at least this long.</summary>
        public void ServerWet(float seconds)
        {
            if (!RequireServer() || !enabled || IsInside) return;
            _wetUntil = Mathf.Max(_wetUntil, Time.time + seconds);
            Sync();
        }

        /// <summary>SERVER: electricity went into it. Full, it's stunned.</summary>
        public void ServerCharge(float amount)
        {
            if (!RequireServer() || !enabled || IsInside || Time.time < _restUntil) return;
            _charge = Charge + amount;
            _chargedAt = Time.time;
            if (_charge < chargeToStun) return;

            _charge = 0f;
            _shockedUntil = Time.time + settings.shockTime;
            _restUntil = _shockedUntil + settings.shockRest;
            _body.ServerStun(settings.shockTime);
            Sync();
        }

        private void FixedUpdate()
        {
            if (!IsSpawned || !IsServer) return;
            if (Time.time >= _waterDue)
            {
                _waterDue = Time.time + WaterCheck;
                if (!IsInside && WaterZone.Any && WaterZone.Covers(Bottom(), WaterDepth)) ServerWet(settings.wetTime);
            }
            Sync();
        }

        private void Sync()
        {
            State now = 0;
            if (Time.time < _wetUntil) now |= State.Wet;
            if (Time.time < _shockedUntil) now |= State.Shocked;
            if (_state.Value != (byte)now) _state.Value = (byte)now;
        }

        // ============================================================
        // ITS SHAPE (every machine)
        // ============================================================

        private static readonly List<Collider> Found = new();
        private readonly List<Collider> _shape = new();
        private float _shapeAt = float.NegativeInfinity;

        /// <summary>Its solid colliders, hitboxes included, looked up again every second (a claimant's come and go). Not
        /// those of someone riding in it.</summary>
        private List<Collider> Shape()
        {
            if (Time.time - _shapeAt > 1f)
            {
                _shapeAt = Time.time;
                _shape.Clear();
                GetComponentsInChildren(false, Found);
                foreach (Collider part in Found)
                    if (!part.isTrigger && part is not WheelCollider && part is not MeshCollider { convex: false } &&
                        part.GetComponentInParent<IWorldBody>() == _body) _shape.Add(part);
            }
            return _shape;
        }

        private static bool Usable(Collider part) => part != null && part.enabled && part.gameObject.activeInHierarchy;

        /// <summary>The closest point on it.</summary>
        public Vector3 Surface(Vector3 from)
        {
            Vector3 best = Center;
            float nearest = float.MaxValue;
            foreach (Collider part in Shape())
            {
                if (!Usable(part)) continue;
                Vector3 point = part.ClosestPoint(from);
                float distance = (point - from).sqrMagnitude;
                if (distance >= nearest) continue;
                nearest = distance;
                best = point;
            }
            return best;
        }

        /// <summary>Its lowest point, under its middle.</summary>
        private Vector3 Bottom()
        {
            Vector3 bottom = Center;
            foreach (Collider part in Shape())
                if (Usable(part)) bottom.y = Mathf.Min(bottom.y, part.bounds.min.y);
            return bottom;
        }

        // ============================================================
        // DEBUG
        // ============================================================

        /// <summary>Its row on a debug sheet (F3).</summary>
        public void DebugRows(DebugSheet sheet)
        {
            string text = IsShocked ? "SHOCKED" : IsWet ? "wet" : "-";
            if (IsShocked && IsWet) text += ", wet";
            if (metal) text += "  (metal)";
            if (IsServer && enabled)
                text += Time.time < _restUntil && !IsShocked ? $"  can't be charged for {_restUntil - Time.time:0.0}s"
                                                            : $"  charge {Charge:0} / {chargeToStun:0}";
            sheet.Row("Elements", text, IsShocked ? DebugStyle.Warn : (Color?)null);
        }

        // With domain reload off, statics survive between plays.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Reported.Clear();
    }
}
