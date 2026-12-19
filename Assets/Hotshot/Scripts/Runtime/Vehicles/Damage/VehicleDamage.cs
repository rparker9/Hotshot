using System;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.Combat;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// How damaged the vehicle is. SERVER-AUTHORITATIVE; everyone reads it.
    ///
    /// Three layers of damage, all decided on the server:
    ///   - Total health: the Health on this object. Zero = wrecked (the engine dies). Gunfire and explosions
    ///     reach it through the usual Hitbox path, so put a Hitbox on the body colliders.
    ///   - Zones: Front, Rear, Left, Right, each 1 (intact) to 0 (destroyed). Every hit also wears down the zone
    ///     it landed in, and each zone hurts the vehicle in its own way (see EFFECTS).
    ///   - Dents: a capped list of dents, turned into a crumpled body on every machine (VehicleDamage.Dents.cs).
    ///   - Holes: a capped list of bullet hits, handed to the shaders (VehicleDamage.Holes.cs): holes on the body,
    ///     cracks on the glass.
    ///   - The crumple zone: how far the nose is folded (VehicleDamage.Crumple.cs). It softens hard head-on crashes.
    ///   - Glass: how cracked each window is from crashes (VehicleDamage.Glass.cs).
    ///   - Scrapes: a capped list of scratched patches, also for the shaders (VehicleDamage.Scrapes.cs).
    ///
    /// Sources of damage:
    ///   - Crashes (Vehicle.Impacted): damage and a dent the size of what hit, both from how fast the surfaces met and
    ///     how heavy the other thing is.
    ///   - Sliding along the scenery (Vehicle.Scraped): scratches, no damage.
    ///   - Gunfire: damage through Health, and a hole where it hit (no dent).
    ///   - Anything else (claimants...): ServerHit.
    ///
    /// Requires: Vehicle + Health on the same object.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Vehicle))]
    [RequireComponent(typeof(Health))]
    public sealed partial class VehicleDamage : NetBehaviour
    {
        [Header("Zones")]
        [Tooltip("Middle of the body (root-local, m). Hits are sorted into zones by where they land around it. " +
                 "Select the vehicle to see the zones drawn in the Scene view.")]
        [SerializeField] private Vector3 zoneCenter = new(0f, 0.9f, 0f);
        [Tooltip("Half the body's size (root-local, m): roughly its half width, half height and half length")]
        [SerializeField] private Vector3 zoneHalfSize = new(1.15f, 0.9f, 2.65f);
        [Tooltip("Damage that takes a zone from intact to destroyed")]
        [SerializeField, Min(1f)] private float zoneStrength = 80f;

        [Header("Effects")]
        [Tooltip("Engine power left when the front is destroyed (1 = no loss)")]
        [SerializeField, Range(0f, 1f)] private float minEnginePower = 0.4f;
        [Tooltip("Steering pull toward a destroyed side, as a share of full steering")]
        [SerializeField, Range(0f, 1f)] private float maxSteerPull = 0.2f;

        [Header("Crashes")]
        [Tooltip("What can damage the vehicle by hitting it. Leave out the Player layer so running into people doesn't hurt it.")]
        [SerializeField] private LayerMask crashLayers = ~0;
        [Tooltip("Crash speed (m/s) below which a crash does no damage. Crash speed = how fast the surfaces closed " +
                 "(along the contact normal, so a scrape is gentle) × the other object's weight factor.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float damageStartSpeed = 3f;
        [Tooltip("Damage per m/s of crash speed above Damage Start Speed")]
        [SerializeField, Min(0f)] private float damagePerSpeed = 6f;
        [Tooltip("Anything at least this heavy (kg) hits at full strength. Lighter objects scale down by their mass: " +
                 "a 40 kg crate at 400 counts 10%. Static scenery and kinematic objects (a carried pickup) are infinitely heavy.")]
        [Unit("kg")][SerializeField, Min(0.01f)] private float fullDamageMass = 400f;
        [Tooltip("Hits within this long (s) of a crash's first one are part of it: only the hardest one does damage. " +
                 "One crash usually touches several colliders. Lower = a roll hurts more, as each landing counts.")]
        [Unit("s")][SerializeField, Min(0f)] private float crashWindow = 0.2f;

        [Header("Dents")]
        [Tooltip("Crash speed (m/s) that starts to dent the body")]
        [Unit("m/s")][SerializeField, Min(0f)] private float dentStartSpeed = 2f;
        [Tooltip("Crash speed (m/s) that makes the biggest dent")]
        [Unit("m/s")][SerializeField, Min(0.1f)] private float dentFullSpeed = 14f;
        [Tooltip("Deepest a dent can be (m), from one crash or many in the same place")]
        [Unit("m")][SerializeField, Min(0f)] private float maxDentDepth = 0.25f;
        [Tooltip("Dent radius (m) for the weakest (x) and the strongest (y) dent")]
        [Unit("m")][SerializeField] private Vector2 dentRadius = new(0.3f, 0.8f);
        [Tooltip("Most dents kept. Past this, new dents deepen the nearest one instead.")]
        [SerializeField, Range(1, 64)] private int maxDents = 24;
        [Tooltip("A new dent this close to an old one (as a share of the old one's radius) deepens it instead of adding another")]
        [SerializeField, Range(0f, 1f)] private float mergeRadius = 0.5f;

        [Header("Bullet holes")]
        [Tooltip("Most holes kept. Past this, each new hole replaces the oldest. At most Hole Slots (the shader's array size).")]
        [SerializeField, Range(1, HoleSlots)] private int maxHoles = HoleSlots;
        [Tooltip("Hole mark width (m) for a hit doing Hole Reference Damage. Weaker hits make smaller marks.")]
        [Unit("m")][SerializeField, Min(0.01f)] private float holeSize = 0.12f;
        [Tooltip("Damage of a hit that makes a Hole Size mark (a typical bullet)")]
        [SerializeField, Min(0.01f)] private float holeReferenceDamage = 30f;
        [Tooltip("Smallest and largest mark width (m), whatever the damage")]
        [Unit("m")][SerializeField] private Vector2 holeSizeLimits = new(0.05f, 0.25f);
        [Tooltip("A hit further than this (m) from the body colliders makes no hole (an explosion on the ground nearby)")]
        [Unit("m")][SerializeField, Min(0f)] private float holeSurfaceTolerance = 0.05f;

        /// <summary>Size of the shader's hole arrays. Must match VEHICLE_HOLE_SLOTS in VehicleDamage.hlsl.</summary>
        public const int HoleSlots = 32;

        /// <summary>DamageInfo.AttackerClientId for damage nobody caused (crashes). 0 would be the host.</summary>
        public const ulong NoAttacker = ulong.MaxValue;

        private const int ZoneCount = 4;

        private Vehicle _vehicle;
        private Health _health;

        private NetworkList<float> _zones;           // condition per VehicleZone, 1 = intact (server-written)
        private NetworkList<VehicleDent> _dents;     // server-written
        private NetworkList<VehicleHole> _holes;     // server-written

        private Collider[] _hitColliders;            // server: the body colliders (each has a Hitbox)
        private uint _nextHoleSerial;                // server

        // Server: the crash being resolved (see crashWindow)
        private float _crashWindowEnd;
        private float _crashDamageDealt;
        private Vector3 _hitHalfLength;              // root-local: see HitHalfLength

        // ============================================================
        // READ (every machine)
        // ============================================================

        /// <summary>Every dent, in the root's local space. Read-only outside the server.</summary>
        public NetworkList<VehicleDent> Dents => _dents;

        /// <summary>EVERY MACHINE: the dent list changed (and once when spawned, for late joiners).</summary>
        public event Action DentsChanged;

        /// <summary>Every bullet hole, in the root's local space. Read-only outside the server.</summary>
        public NetworkList<VehicleHole> Holes => _holes;

        /// <summary>EVERY MACHINE: the hole list changed (and once when spawned, for late joiners).</summary>
        public event Action HolesChanged;

        public Health Health => _health;

        /// <summary>
        /// SERVER, while Health.Damaged is raised: how far the hit reaches either side of its point (root-local, m), when
        /// something wide hit. Zero for a bullet.
        /// </summary>
        public Vector3 HitHalfLength => _hitHalfLength;

        /// <summary>Total health is gone: the engine is dead.</summary>
        public bool IsWrecked => _health != null && _health.IsDead;

        /// <summary>1 = intact, 0 = destroyed. 1 until the server's values arrive.</summary>
        public float Condition(VehicleZone zone)
        {
            int i = (int)zone;
            return _zones != null && i < _zones.Count ? _zones[i] : 1f;
        }

        // ============================================================
        // EFFECTS (read by the modules)
        // ============================================================

        /// <summary>Share of engine power left (0..1). Zero when wrecked.</summary>
        public float EnginePower => IsWrecked ? 0f : Mathf.Lerp(minEnginePower, 1f, Condition(VehicleZone.Front));

        /// <summary>Steering added by a bent frame, -1..1 like VehicleControls.Steer. Negative pulls left.</summary>
        public float SteerPull => (Condition(VehicleZone.Left) - Condition(VehicleZone.Right)) * maxSteerPull;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake()
        {
            _zones = new NetworkList<float>();
            _dents = new NetworkList<VehicleDent>();
            _holes = new NetworkList<VehicleHole>();
            _scrapes = new NetworkList<VehicleScrape>();
            _nose = new NetworkList<float>();
            _glass = new NetworkList<float>();
            _vehicle = GetComponent<Vehicle>();
            _health = GetComponent<Health>();

            Hitbox[] hitboxes = GetComponentsInChildren<Hitbox>(true);
            _hitColliders = new Collider[hitboxes.Length];
            for (int i = 0; i < hitboxes.Length; i++) _hitColliders[i] = hitboxes[i].GetComponent<Collider>();
            if (hitboxes.Length == 0)
                Debug.LogError($"[VehicleDamage] {name}: no Hitbox on the body colliders, so gunfire can't hurt it.", this);

            InitDents();
            InitHoles();
            InitNose();
        }

        /// <summary>Every machine, every frame: show what changed (dents bend the body, holes and scrapes go to the shaders).</summary>
        private void LateUpdate()
        {
            PresentDents();
            PresentHoles();
            PresentScrapes();
            PresentGlass();
        }

        public override void OnDestroy()
        {
            DestroyDents();
            base.OnDestroy();
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer)
            {
                _zones.Clear();
                for (int i = 0; i < ZoneCount; i++) _zones.Add(1f);
                _dents.Clear();
                _holes.Clear();
                _nextHoleSerial = 0;
                ServerClearScrapes();
                ServerResetNose();
                ServerResetGlass();

                _vehicle.Impacted += OnImpacted;
                _vehicle.Scraped += OnScraped;
                _health.Damaged += OnDamaged;
            }

            _dents.OnListChanged += OnDentsListChanged;
            _holes.OnListChanged += OnHolesListChanged;
            _scrapes.OnListChanged += OnScrapesListChanged;
            _nose.OnListChanged += OnNoseListChanged;
            _glass.OnListChanged += OnGlassListChanged;
            DentsChanged?.Invoke();   // clients: the lists arrived with the spawn
            HolesChanged?.Invoke();
            _scrapesDirty = true;
            _glassDirty = true;
            ReadNose();
        }

        public override void OnNetworkDespawn()
        {
            _dents.OnListChanged -= OnDentsListChanged;
            _holes.OnListChanged -= OnHolesListChanged;
            _scrapes.OnListChanged -= OnScrapesListChanged;
            _nose.OnListChanged -= OnNoseListChanged;
            _glass.OnListChanged -= OnGlassListChanged;
            if (IsServer)
            {
                _vehicle.Impacted -= OnImpacted;
                _vehicle.Scraped -= OnScraped;
                _health.Damaged -= OnDamaged;
            }
        }

        private void OnDentsListChanged(NetworkListEvent<VehicleDent> change) => DentsChanged?.Invoke();
        private void OnHolesListChanged(NetworkListEvent<VehicleHole> change) => HolesChanged?.Invoke();

        // ============================================================
        // SERVER API
        // ============================================================

        /// <summary>
        /// Hurt the vehicle at a world point: damage through Health (which also wears down the zone it lands in),
        /// and a dent if dentStrength is above 0. For claimants, falling rocks, scripted events...
        /// </summary>
        /// <param name="damage">Point and Direction are world space. Direction = which way the blow pushes;
        /// zero = straight toward the middle of the body. AttackerClientId: NoAttacker unless a player caused it
        /// (a player's hit on the body also leaves a bullet hole).</param>
        /// <param name="dentStrength">0 = no dent, 1 = the biggest dent.</param>
        public void ServerHit(in DamageInfo damage, float dentStrength)
        {
            if (!RequireServer()) return;

            if (dentStrength > 0f)
                ServerAddDent(damage.Point, damage.Direction, Mathf.Clamp01(dentStrength), Vector3.zero, sameCrash: false);

            if (damage.Amount > 0f)
                _health.ServerApplyDamage(damage);   // raises Damaged -> OnDamaged -> zone wear
        }

        // ============================================================
        // SERVER INTERNALS
        // ============================================================

        private void OnImpacted(VehicleImpact impact)
        {
            if (impact.Other != null && (crashLayers & (1 << impact.Other.gameObject.layer)) == 0) return;

            // Crash speed: how fast the surfaces met (a scrape barely closes), scaled by how heavy the other thing is.
            // Measured from the hit itself, not from how much the van moved, so a heavy thing hitting a parked van
            // hurts it as much as the van hitting that thing.
            float crashSpeed = impact.ClosingSpeed * MassFactor(impact.OtherBody);

            // One crash = several contacts in a few steps. Only the hardest of them counts, once. The window runs from the
            // first, so each landing of a long roll is a crash of its own.
            bool sameCrash = Time.time <= _crashWindowEnd;
            if (!sameCrash)
            {
                _crashDamageDealt = 0f;
                _crashGlassDealt = 0f;
                _crashWindowEnd = Time.time + crashWindow;
            }

            float total = Mathf.Max(0f, crashSpeed - damageStartSpeed) * damagePerSpeed * NoseDamageScale(impact);
            float amount = Mathf.Max(0f, total - _crashDamageDealt);
            _crashDamageDealt = Mathf.Max(_crashDamageDealt, total);

            ServerCrackGlass(impact.Point, crashSpeed);

            float dent = Mathf.InverseLerp(dentStartSpeed, dentFullSpeed, crashSpeed);

            if (dent > 0f && !impact.Crumpled) ServerAddDent(impact.Point, impact.Normal, dent, impact.HalfSize, sameCrash);

            SplitSize(impact.HalfSize, out _hitHalfLength, out _);
            ServerHit(new DamageInfo
            {
                Amount = amount,
                Point = impact.Point,
                Direction = impact.Normal,
                AttackerClientId = NoAttacker,
            }, 0f);
            _hitHalfLength = Vector3.zero;
        }

        /// <summary>0..1: how hard the other object can hit. Scenery and kinematic bodies count as infinitely heavy.</summary>
        private float MassFactor(Rigidbody other)
        {
            if (other == null || other.isKinematic) return 1f;
            return Mathf.Clamp01(other.mass / fullDamageMass);
        }

        /// <summary>
        /// Health took damage (crash, gunfire, ServerHit): wear down the zone it landed in. A player's shot
        /// (anything with an attacker) also leaves a hole.
        /// </summary>
        private void OnDamaged(DamageInfo damage)
        {
            int zone = (int)ZoneAt(transform.InverseTransformPoint(damage.Point));
            _zones[zone] = Mathf.Max(0f, _zones[zone] - damage.Amount / zoneStrength);

            if (damage.AttackerClientId != NoAttacker)
                ServerAddHole(damage);
        }

        private void ServerAddHole(in DamageInfo damage)
        {
            // Only hits on the body itself: an explosion's point is out on the ground, not on us.
            if (!OnBodySurface(damage.Point)) return;
            if (damage.Direction.sqrMagnitude < 1e-6f) return;   // no way to know which way to project it

            float size = holeSize * Mathf.Sqrt(damage.Amount / holeReferenceDamage);
            var hole = new VehicleHole
            {
                Point = Unfold(transform.InverseTransformPoint(damage.Point)),
                Direction = transform.InverseTransformDirection(damage.Direction).normalized,
                Size = Mathf.Clamp(size, holeSizeLimits.x, holeSizeLimits.y),
                Serial = _nextHoleSerial++,
            };

            if (_holes.Count < maxHoles)
            {
                _holes.Add(hole);
                return;
            }

            // Full: replace the oldest.
            int oldest = 0;
            for (int i = 1; i < _holes.Count; i++)
                if (_holes[i].Serial < _holes[oldest].Serial) oldest = i;
            _holes[oldest] = hole;
        }

        private bool OnBodySurface(Vector3 worldPoint)
        {
            float limit = holeSurfaceTolerance * holeSurfaceTolerance;
            foreach (Collider body in _hitColliders)
                if (body != null && (body.ClosestPoint(worldPoint) - worldPoint).sqrMagnitude <= limit)
                    return true;
            return false;
        }

        /// <summary>Which zone a root-local point is in: whichever side of the body it's furthest toward.</summary>
        private VehicleZone ZoneAt(Vector3 local)
        {
            Vector3 offset = local - zoneCenter;
            float side = offset.x / Mathf.Max(0.01f, zoneHalfSize.x);
            float length = offset.z / Mathf.Max(0.01f, zoneHalfSize.z);

            if (Mathf.Abs(length) >= Mathf.Abs(side))
                return length >= 0f ? VehicleZone.Front : VehicleZone.Rear;
            return side >= 0f ? VehicleZone.Right : VehicleZone.Left;
        }

        /// <summary>A box's half size as a line along its longest side, and half its width across that.</summary>
        private static void SplitSize(Vector3 halfSize, out Vector3 halfLength, out float halfWidth)
        {
            int longest = halfSize.x >= halfSize.y ? (halfSize.x >= halfSize.z ? 0 : 2) : (halfSize.y >= halfSize.z ? 1 : 2);
            halfLength = Vector3.zero;
            halfLength[longest] = halfSize[longest];
            halfWidth = Mathf.Max(halfSize[(longest + 1) % 3], halfSize[(longest + 2) % 3]);
        }

        /// <param name="halfSize">Half the size of what hit, on the root's axes (m). Zero = a point.</param>
        /// <param name="sameCrash">Another contact of the crash that's already denting it: a dent right there is made at
        /// least this deep, rather than deepened again.</param>
        private void ServerAddDent(Vector3 worldPoint, Vector3 worldDirection, float strength, Vector3 halfSize, bool sameCrash)
        {
            SplitSize(halfSize, out Vector3 halfLength, out float halfWidth);
            Vector3 point = Unfold(transform.InverseTransformPoint(worldPoint));
            Vector3 direction = transform.InverseTransformDirection(worldDirection);
            if (direction.sqrMagnitude < 1e-6f) direction = zoneCenter - point;   // documented default: toward the middle
            if (direction.sqrMagnitude < 1e-6f) return;                           // hit dead centre: no way to push
            direction.Normalize();

            var dent = new VehicleDent
            {
                Point = point,
                HalfLength = halfLength,
                HalfWidth = halfWidth,
                Direction = direction,
                Radius = Mathf.Lerp(dentRadius.x, dentRadius.y, strength),
                Depth = strength * maxDentDepth,
            };
            if (dent.Depth <= 0f) return;

            // Deepen a dent that's close enough and about as long (a pole doesn't push in the whole bumper), or (with the
            // list full) the nearest one.
            int nearest = -1;
            float nearestDistance = float.MaxValue;
            for (int i = 0; i < _dents.Count; i++)
            {
                float distance = Vector3.Distance(_dents[i].Point, point);
                if (distance < nearestDistance)
                {
                    nearest = i;
                    nearestDistance = distance;
                }
            }

            bool closeEnough = nearest >= 0
                && nearestDistance <= _dents[nearest].Radius * (sameCrash ? 1f : mergeRadius)
                && Mathf.Abs(_dents[nearest].HalfLength.magnitude - halfLength.magnitude) <= dent.Radius;
            if (!closeEnough && _dents.Count < maxDents)
            {
                _dents.Add(dent);
                return;
            }

            VehicleDent old = _dents[nearest];
            _dents[nearest] = new VehicleDent
            {
                Point = old.Point,
                HalfLength = old.HalfLength.sqrMagnitude >= halfLength.sqrMagnitude ? old.HalfLength : halfLength,
                HalfWidth = Mathf.Max(old.HalfWidth, halfWidth),
                Direction = (old.Direction * old.Depth + dent.Direction * dent.Depth).normalized,
                Radius = Mathf.Max(old.Radius, dent.Radius),
                Depth = sameCrash && closeEnough
                    ? Mathf.Max(old.Depth, dent.Depth)
                    : Mathf.Min(maxDentDepth, old.Depth + dent.Depth * 0.5f),
            };
        }

        // ============================================================
        // EDITOR
        // ============================================================

        private void OnDrawGizmosSelected()
        {
            Gizmos.matrix = transform.localToWorldMatrix;

            // The body box and the diagonals that split it into Front / Rear / Left / Right.
            Gizmos.color = new Color(1f, 0.6f, 0.2f, 0.9f);
            Gizmos.DrawWireCube(zoneCenter, zoneHalfSize * 2f);
            Vector3 c = zoneCenter, h = zoneHalfSize;
            Gizmos.DrawLine(c + new Vector3(-h.x, 0f, -h.z), c + new Vector3(h.x, 0f, h.z));
            Gizmos.DrawLine(c + new Vector3(h.x, 0f, -h.z), c + new Vector3(-h.x, 0f, h.z));

            if (_dents == null || !IsSpawned) return;
            Gizmos.color = Color.red;
            foreach (VehicleDent dent in _dents)
            {
                Gizmos.DrawWireSphere(dent.Point, dent.Radius);
                Gizmos.DrawLine(dent.Point - dent.HalfLength, dent.Point + dent.HalfLength);
                Gizmos.DrawLine(dent.Point, dent.Point + dent.Direction * dent.Depth * 4f);
            }
        }
    }
}
