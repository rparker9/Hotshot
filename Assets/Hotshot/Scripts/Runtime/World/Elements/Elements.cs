using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// What the elements do to one body: beside the IWorldBody of a prop, the vehicle, a claimant, a character. What it's
    /// made of (metal) is set here; what's happening to it (wet, shocked, burning, frozen) is worked out on the SERVER and synced.
    ///   - Wet: from water (WaterZone) or ServerWet. Dries by itself.
    ///   - Heat, and burning: Elements.Fire.cs. Cold, and being frozen: Elements.Ice.cs.
    ///   - Superheat, and going critical (exploding): Elements.Critical.cs.
    ///   - Havoc: its gravity gone wild: Elements.Havoc.cs.
    ///   - Charge: arcs add to it (ServerCharge) and it drains away. Full: the body is stunned (IWorldBody.ServerStun), then
    ///     can't be charged for a while, so a fast gun can't hold anyone down.
    /// An arc's damage isn't here: whatever makes it deals it (Combat's ArcStrike). Someone seated in a vehicle is out of reach.
    /// Elements.Looks.cs shows it.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]   // LateUpdate: ice is drawn on the body once it has moved (Elements.IceLooks.cs)
    public sealed partial class Elements : NetBehaviour
    {
        [Flags]
        private enum State : byte { Wet = 1, Shocked = 2, Burning = 4, Frozen = 8, Havoc = 16 }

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
            _state.OnValueChanged += OnStateChanged;
            if (enabled && _body is PropBody) DebugSubjects.Add(this, new ElementsDebugSubject(this));   // the others show it on their own sheet
        }

        public override void OnNetworkDespawn()
        {
            _state.OnValueChanged -= OnStateChanged;
            StayGone();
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
            if (!RequireServer() || !enabled || IsInside || IsIced) return;   // ice doesn't get wet: it thaws wet
            _wetUntil = Mathf.Max(_wetUntil, Time.time + seconds);
            PutOut();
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
            if (!enabled || TickCritical()) return;
            FreezeAndThaw();
            TickHavoc();
            Burn();
            GroundFire.ServerTick(settings);
            Sync();
        }

        private void Sync()
        {
            State now = 0;
            if (Time.time < _wetUntil) now |= State.Wet;
            if (Time.time < _shockedUntil) now |= State.Shocked;
            if (IsAlight) now |= State.Burning;
            if (IsIced) now |= State.Frozen;
            if (HavocOn && !_blown) now |= State.Havoc;
            if (_state.Value != (byte)now) _state.Value = (byte)now;
        }

        // ============================================================
        // FINDING OTHERS
        // ============================================================

        private const float BodySize = 4f;   // m a body can reach out from its middle (the truck): widens searches only

        private static Collider[] _overlap = new Collider[128];
        private static RaycastHit[] _between = new RaycastHit[32];

        /// <summary>Every body within reach of a point, into your list (cleared first). Not people inside a vehicle.</summary>
        public static void Near(Vector3 at, float reach, List<Elements> into)
        {
            into.Clear();
            int count;
            while ((count = Physics.OverlapSphereNonAlloc(at, reach, _overlap, ~0, QueryTriggerInteraction.Ignore)) == _overlap.Length)
                _overlap = new Collider[_overlap.Length * 2];   // full: there may be more
            for (int i = 0; i < count; i++)
            {
                Elements elements = Of(_overlap[i]);
                if (elements != null && !elements.IsInside && !into.Contains(elements)) into.Add(elements);
            }
        }

        /// <summary>The ground or a wall is between two points. Bodies don't count.</summary>
        public static bool Blocked(Vector3 from, Vector3 to)
        {
            Vector3 way = to - from;
            float length = way.magnitude;
            if (length < 0.01f) return false;
            int count;
            while ((count = Physics.RaycastNonAlloc(from, way / length, _between, length, ~0, QueryTriggerInteraction.Ignore)) == _between.Length)
                _between = new RaycastHit[_between.Length * 2];
            for (int i = 0; i < count; i++)
                if (WorldBodies.Of(_between[i].collider) == null) return true;
            return false;
        }

        /// <summary>For searches from a body's middle: this much further than from its surface.</summary>
        internal static float SearchMargin => BodySize;

        // ============================================================
        // ITS SHAPE (every machine)
        // ============================================================

        private static readonly List<Collider> Found = new();
        private readonly List<Collider> _shape = new();
        private float _shapeAt = float.NegativeInfinity;

        private static int _hitboxLayer = -1;

        /// <summary>Its solid colliders, looked up again every second (a claimant's come and go). Not those of someone riding
        /// in it. With hitboxes, only those: they follow the body, while a character's walking capsule stays upright when it's
        /// down.</summary>
        private List<Collider> Shape()
        {
            if (Time.time - _shapeAt > 1f)
            {
                _shapeAt = Time.time;
                _shape.Clear();
                if (_hitboxLayer < 0) _hitboxLayer = LayerMask.NameToLayer("Hitbox");
                bool hitboxes = false;
                GetComponentsInChildren(false, Found);
                foreach (Collider part in Found)
                {
                    if (part.isTrigger || part is WheelCollider or MeshCollider { convex: false } ||
                        part.GetComponentInParent<IWorldBody>() != _body) continue;
                    _shape.Add(part);
                    hitboxes |= part.gameObject.layer == _hitboxLayer;
                }
                if (hitboxes) _shape.RemoveAll(part => part.gameObject.layer != _hitboxLayer);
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

        /// <summary>How big it is, next to a person (1): its longest side.</summary>
        private float Size()
        {
            bool any = false;
            Bounds all = default;
            foreach (Collider part in Shape())
            {
                if (!Usable(part)) continue;
                if (any) all.Encapsulate(part.bounds);
                else all = part.bounds;
                any = true;
            }
            return any ? Mathf.Max(all.size.x, all.size.y, all.size.z) / 1.8f : 1f;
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
            string text = (IsShocked ? "SHOCKED " : "") + (IsBurning ? "BURNING " : "") + (IsFrozen ? "FROZEN " : "") + (IsWet ? "wet" : "");
            if (text.Length == 0) text = "-";
            if (metal) text += "  (metal)";
            else if (flammable) text += "  (flammable)";
            if (IsServer && enabled)
                text += Time.time < _restUntil && !IsShocked ? $"  can't be charged for {_restUntil - Time.time:0.0}s"
                                                            : $"  charge {Charge:0} / {chargeToStun:0}";
            sheet.Row("Elements", text, IsShocked || IsBurning || IsFrozen ? DebugStyle.Warn : (Color?)null);
            if (IsServer && enabled && !metal)
                sheet.Row("Heat", IsAlight ? $"burns for {_burnUntil - Time.time:0.0}s"
                                : Time.time < _coolUntil ? $"can't catch for {_coolUntil - Time.time:0.0}s" : $"{Heat:0} / {heatToBurn:0}");
            if (IsServer && enabled) DebugHavoc(sheet);
            if (IsServer && enabled)
                sheet.Row("Superheat", Time.time < _settledAt ? $"can't go critical for {_settledAt - Time.time:0.0}s"
                                     : $"{Superheat * 100f:0}% of {CriticalTime:0.0}s of beam" + (Superheat >= settings.unstable ? "  UNSTABLE" : ""),
                          Superheat >= settings.unstable ? DebugStyle.Warn : (Color?)null);
            if (IsServer && enabled)
                sheet.Row("Cold", IsIced ? $"frozen for {_frozenUntil - Time.time:0.0}s"
                                : Time.time < _warmUntil ? $"can't freeze for {_warmUntil - Time.time:0.0}s" : $"{Cold:0} / {coldToFreeze:0}");
        }

        // With domain reload off, statics survive between plays.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Reported.Clear();
            ServerWentCritical = null;   // CriticalBlast listens again, after this
        }
    }
}
