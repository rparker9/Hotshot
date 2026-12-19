using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// The crumple zone: in a hard crash into the scenery the nose folds and slows the vehicle over a few physics steps,
    /// instead of the wall stopping it in one. It stays folded, looks and colliders.
    ///
    /// SERVER, each step just before physics (ServerCrumple): look ahead of the nose, in columns across its width. Where
    /// the scenery would be reached this step, fast enough:
    ///   - the vehicle loses speed: how deep it folds goes with how fast it hit, Max Crush at Crush Full Speed. With less
    ///     nose left than that, it has to stop in what's left, so it stops harder
    ///   - those columns fold just enough to stay clear, and drag their neighbours along
    /// So the wall itself only ever meets a slow vehicle, or one with no nose left: that crash is an ordinary one.
    /// Not for things with a Rigidbody (crates, other vehicles): those give way themselves.
    ///
    /// EVERY MACHINE: the columns' depths bend the nose (VehicleDamage.Dents.cs), shorten its colliders, and take the
    /// headlights and the front tyres' visuals along. Dents, holes and scrapes are kept where they'd be on the unfolded
    /// body (Unfold) and shown folded (Fold), so they stay on the same piece of metal.
    /// </summary>
    public sealed partial class VehicleDamage
    {
        [Header("Crumple zone")]
        [Tooltip("Where the nose starts (root-local z, m): in front of the cabin. Everything ahead of it folds.")]
        [Unit("m")][SerializeField] private float noseStart = 0.7f;
        [Tooltip("Crash speed (m/s) that starts to fold the nose. Slower hits only dent.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float crushStartSpeed = 8f;
        [Tooltip("Crash speed (m/s) that folds the whole Max Crush. Higher = folds less, stops harder.")]
        [Unit("m/s")][SerializeField, Min(1f)] private float crushFullSpeed = 30f;
        [Tooltip("Furthest the nose can fold (m), over all crashes. Higher = softer crashes, shorter truck. 0 = no crumple zone.")]
        [Unit("m")][SerializeField, Min(0f)] private float maxCrush = 0.6f;
        [Tooltip("How far the hood buckles upward (m) when the nose is fully folded")]
        [Unit("m")][SerializeField, Min(0f)] private float hoodBuckle = 0.25f;
        [Tooltip("Damage multiplier for a head-on crash with the nose already fully folded (1 = no worse than the first)")]
        [SerializeField, Min(1f)] private float crushedDamage = 1.5f;

        private const int NoseColumns = 5;            // left to right
        private const float CrushEndSpeed = 2f;       // m/s: below this the wall can stop it
        private const float CrushMemory = 0.2f;       // s after the last fold that it's still the same crash
        private const float MinRoom = 0.03f;          // m of nose left below which it's solid
        private const float NeighbourDrag = 0.5f;     // m less folded per m away from a folded column
        private const float MinFacing = 0.6f;         // how squarely a surface must face the nose: a ramp doesn't fold it
        private const float CastBack = 0.4f;          // m the look ahead starts behind the bumper, so touching still counts
        private const float Clearance = 0.02f;        // m kept between the folded nose and the wall
        private const float CrushedPaint = 0.4f;      // UV3 damage where fully folded: some paint off, not all

        private sealed class NoseBox
        {
            public BoxCollider Box;
            public Vector3 Center, Size;   // as in the prefab
            public float Front;            // root-local z
        }

        private NetworkList<float> _nose;                       // server-written: how far each column is folded (m)
        private readonly float[] _crush = new float[NoseColumns];
        private readonly List<NoseBox> _noseBoxes = new();
        private readonly List<(Transform Part, Vector3 Home)> _noseParts = new();   // lamps; Home is root-local, unfolded
        private readonly RaycastHit[] _noseHits = new RaycastHit[16];
        private Vector3 _noseMin, _noseMax;                     // root-local, unfolded
        private bool _noseReady;

        // Server: the crash folding it now
        private float _crushUntil = -1f;
        private float _crushSpeed;

        /// <summary>How far the most folded part of the nose is pushed in (m).</summary>
        public float NoseCrush => Mathf.Max(_crush);

        // ============================================================
        // SETUP
        // ============================================================

        /// <summary>Awake: the nose is the body colliders that reach the front.</summary>
        private void InitNose()
        {
            float front = float.MinValue;
            foreach (Collider body in _hitColliders)
                if (body is BoxCollider box) front = Mathf.Max(front, RootBounds(box).max.z);

            bool any = false;
            var nose = new Bounds();
            foreach (Collider body in _hitColliders)
            {
                if (body is not BoxCollider box) continue;
                Bounds bounds = RootBounds(box);
                if (bounds.max.z < front - 0.15f) continue;
                if (Quaternion.Angle(box.transform.rotation, transform.rotation) > 0.1f || (box.transform.lossyScale - Vector3.one).sqrMagnitude > 1e-4f)
                {
                    Debug.LogError($"[VehicleDamage] {name}: '{box.name}' is rotated or scaled, so the nose can't fold. " +
                                   "Use the BoxCollider's own Center and Size instead.", box);
                    return;
                }
                _noseBoxes.Add(new NoseBox { Box = box, Center = box.center, Size = box.size, Front = bounds.max.z });
                if (any) nose.Encapsulate(bounds);
                else nose = bounds;
                any = true;
            }
            if (!any || front - noseStart <= maxCrush)
            {
                Debug.LogError($"[VehicleDamage] {name}: no room to fold the nose (Nose Start {noseStart} m, front {front:0.00} m, " +
                               $"Max Crush {maxCrush} m). Lower Nose Start or Max Crush, and check the body has BoxColliders with Hitboxes.", this);
                return;
            }
            _noseMin = nose.min;
            _noseMax = nose.max;

            // Lamps ride along. A lamp under another lamp moves with that one.
            foreach (Light lamp in GetComponentsInChildren<Light>(true))
            {
                Vector3 rest = transform.InverseTransformPoint(lamp.transform.position);
                Transform parent = lamp.transform.parent;
                if (rest.z > noseStart && (parent == null || parent.GetComponentInParent<Light>(true) == null))
                    _noseParts.Add((lamp.transform, rest));
            }
            _noseReady = true;
        }

        private Bounds RootBounds(BoxCollider box)
        {
            var bounds = new Bounds(transform.InverseTransformPoint(box.transform.TransformPoint(box.center)), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? -0.5f : 0.5f, (i & 2) == 0 ? -0.5f : 0.5f, (i & 4) == 0 ? -0.5f : 0.5f);
                bounds.Encapsulate(transform.InverseTransformPoint(box.transform.TransformPoint(box.center + Vector3.Scale(box.size, corner))));
            }
            return bounds;
        }

        // ============================================================
        // THE SHAPE (every machine)
        // ============================================================

        private float ColumnWidth => (_noseMax.x - _noseMin.x) / NoseColumns;
        private float ColumnX(int column) => _noseMin.x + (column + 0.5f) * ColumnWidth;

        /// <summary>How far the nose is folded at this place across its width (root-local x), m.</summary>
        private float CrushAt(float x)
        {
            float at = Mathf.Clamp((x - ColumnX(0)) / ColumnWidth, 0f, NoseColumns - 1);
            int left = Mathf.Min((int)at, NoseColumns - 2);
            return Mathf.Lerp(_crush[left], _crush[left + 1], at - left);
        }

        /// <summary>How folding moves a point of the unfolded body (root-local): back, the most at the bumper, and the hood up.</summary>
        private Vector3 FoldOffset(Vector3 p)
        {
            if (!_noseReady || p.z <= noseStart) return Vector3.zero;
            float crush = CrushAt(p.x);
            if (crush <= 0f) return Vector3.zero;

            float t = Mathf.Clamp01((p.z - noseStart) / (_noseMax.z - noseStart));   // 0 at the cabin, 1 at the bumper
            float height = Mathf.Clamp01((p.y - _noseMin.y) / (_noseMax.y - _noseMin.y));
            float buckle = (hoodBuckle * height * height + crumple * 0.1f * Crease(p)) * Mathf.Sin(Mathf.PI * t) * crush / maxCrush;
            return new Vector3(0f, buckle, -crush * t * Mathf.Sqrt(t));
        }

        /// <summary>Where a point of the unfolded body is now (root-local).</summary>
        private Vector3 Fold(Vector3 p) => p + FoldOffset(p);

        /// <summary>The point of the unfolded body that's here now (root-local): undoes Fold.</summary>
        private Vector3 Unfold(Vector3 here)
        {
            Vector3 p = here;
            for (int i = 0; i < 8; i++) p = here - FoldOffset(p);
            return p;
        }

        /// <summary>How far back (m) the visual of a tyre is shoved, so it doesn't stick out of a folded nose.</summary>
        /// <param name="mount">The wheel's mount, root-local.</param>
        public float TyreShove(Vector3 mount, float tyreRadius)
        {
            if (!_noseReady || mount.z <= noseStart) return 0f;
            return Mathf.Max(0f, CrushAt(mount.x) - (_noseMax.z - mount.z - tyreRadius));
        }

        private void OnNoseListChanged(NetworkListEvent<float> change) => ReadNose();

        /// <summary>The list changed, or just spawned: fold to match.</summary>
        private void ReadNose()
        {
            if (!_noseReady || _nose.Count < NoseColumns) return;   // still arriving
            for (int i = 0; i < NoseColumns; i++) _crush[i] = _nose[i];
            ApplyNose();
        }

        private void ApplyNose()
        {
            // One box across the whole width: as short as the most folded column.
            float front = _noseMax.z - NoseCrush;
            foreach (NoseBox nose in _noseBoxes)
            {
                float cut = Mathf.Max(0f, nose.Front - front);
                nose.Box.size = nose.Size - new Vector3(0f, 0f, cut);
                nose.Box.center = nose.Center - new Vector3(0f, 0f, cut * 0.5f);
            }
            foreach ((Transform part, Vector3 rest) in _noseParts)
                if (part != null) part.position = transform.TransformPoint(Fold(rest));

            _dentsDirty = _holesDirty = _scrapesDirty = true;   // they're drawn on the folded body
        }

        // ============================================================
        // SERVER
        // ============================================================

        private void ServerResetNose()
        {
            _nose.Clear();
            for (int i = 0; i < NoseColumns; i++) _nose.Add(0f);
            _crushUntil = -1f;
        }

        /// <summary>SERVER: a contact this fast is the rest of the crash the nose is already taking, not another one.</summary>
        internal bool ServerAbsorbed(float closingSpeed) => Time.time < _crushUntil && closingSpeed <= _crushSpeed;

        /// <summary>Damage multiplier for a hit from this direction: a folded nose protects less.</summary>
        private float NoseDamageScale(in VehicleImpact impact)
        {
            if (!_noseReady || maxCrush <= 0f || Vector3.Dot(-impact.Normal, transform.forward) < MinFacing) return 1f;
            if (ZoneAt(transform.InverseTransformPoint(impact.Point)) != VehicleZone.Front) return 1f;
            return Mathf.Lerp(1f, crushedDamage, NoseCrush / maxCrush);
        }

        /// <summary>SERVER: last thing before each physics step.</summary>
        internal void ServerCrumple(float dt)
        {
            if (!_noseReady || maxCrush <= 0f) return;

            Rigidbody rb = _vehicle.Body;
            Vector3 velocity = rb.linearVelocity, spin = rb.angularVelocity;
            bool sameCrash = Time.time < _crushUntil;
            float minSpeed = sameCrash ? CrushEndSpeed : crushStartSpeed;
            float speed = velocity.magnitude;
            if (speed < minSpeed || Vector3.Dot(velocity, transform.forward) <= 0f) return;

            // Which columns reach something this step?
            Vector3 center = rb.worldCenterOfMass;
            Vector3 toward = velocity / speed;
            var gaps = new Vector4();   // columns 0..3; the last one beside it
            float lastGap = 0f, sumX = 0f, closing = 0f, room = float.MaxValue;
            int hits = 0, first = -1, last = -1;
            uint reached = 0;
            Vector3 normal = Vector3.zero;
            Collider other = null;
            for (int i = 0; i < NoseColumns; i++)
            {
                if (!LookAhead(i, toward, speed * dt, out RaycastHit hit, out float gap)) continue;
                Vector3 front = transform.TransformPoint(ColumnFront(i));
                float into = -Vector3.Dot(velocity + Vector3.Cross(spin, front - center), hit.normal);
                if (into < minSpeed) continue;

                if (i < 4) gaps[i] = gap; else lastGap = gap;
                reached |= 1u << i;
                normal += hit.normal;
                if (into > closing) { closing = into; other = hit.collider; }
                room = Mathf.Min(room, maxCrush - _crush[i]);
                sumX += ColumnX(i);
                if (first < 0) first = i;
                last = i;
                hits++;
            }
            if (hits == 0 || room < MinRoom) return;   // nothing, or no nose left: an ordinary crash
            normal.Normalize();
            float facing = -Vector3.Dot(normal, transform.forward);
            if (facing < MinFacing) return;

            if (!sameCrash)
            {
                _crushSpeed = closing;
                _vehicle.ServerRaiseImpact(new VehicleImpact
                {
                    Point = transform.TransformPoint(new Vector3(sumX / hits, (_noseMin.y + _noseMax.y) * 0.5f, _noseMax.z - NoseCrush)),
                    HalfSize = new Vector3((last - first) * 0.5f * ColumnWidth, 0f, 0f),
                    Normal = normal,
                    Speed = speed,
                    Impulse = rb.mass * closing,
                    ClosingSpeed = closing,
                    Other = other,
                    Crumpled = true,
                });
            }
            _crushUntil = Time.time + CrushMemory;

            // Speed left after this step. Losing the same share of it every step folds it by speed × seconds in all.
            float seconds = Mathf.Min(maxCrush / crushFullSpeed, room * facing / closing);
            float speedAfter = closing * seconds / (seconds + dt);

            // Push back where it hit, side to side, but level with the centre of mass: it doesn't pitch up or dive.
            Vector3 arm = transform.TransformPoint(new Vector3(sumX / hits, 0f, _noseMax.z - NoseCrush)) - center;
            arm -= Vector3.Project(arm, transform.up);
            float change = -Vector3.Dot(velocity + Vector3.Cross(spin, arm), normal) - speedAfter;
            if (change > 0f)
            {
                Quaternion axes = rb.rotation * rb.inertiaTensorRotation;
                Vector3 turn = Quaternion.Inverse(axes) * Vector3.Cross(arm, normal);
                Vector3 inertia = rb.inertiaTensor;
                turn = axes * new Vector3(turn.x / inertia.x, turn.y / inertia.y, turn.z / inertia.z);   // spin per N·s
                float impulse = change / (1f / rb.mass + Vector3.Dot(Vector3.Cross(turn, arm), normal));
                velocity += normal * (impulse / rb.mass);
                spin += turn * impulse;
                rb.linearVelocity = velocity;
                rb.angularVelocity = spin;
            }

            // Fold each column just enough to stay clear of it this step.
            for (int i = 0; i < NoseColumns; i++)
            {
                if ((reached & (1u << i)) == 0) continue;
                Vector3 front = transform.TransformPoint(ColumnFront(i));
                float into = -Vector3.Dot(velocity + Vector3.Cross(spin, front - center), normal);
                float needed = into * dt + Clearance - (i < 4 ? gaps[i] : lastGap);
                if (needed > 0f) _crush[i] = Mathf.Min(maxCrush, _crush[i] + needed / facing);
            }
            for (int i = 0; i < NoseColumns; i++)   // neighbours are dragged along
                for (int j = first; j <= last; j++)
                    if ((reached & (1u << j)) != 0)
                        _crush[i] = Mathf.Max(_crush[i], _crush[j] - Mathf.Abs(i - j) * ColumnWidth * NeighbourDrag);

            // The list tells everyone, this machine too. All written from a copy: each write calls ReadNose.
            var folded = (float[])_crush.Clone();
            for (int i = 0; i < NoseColumns; i++)
                if (!Mathf.Approximately(_nose[i], folded[i])) _nose[i] = folded[i];
        }

        /// <summary>Middle of a column's front as it's folded now (root-local).</summary>
        private Vector3 ColumnFront(int column) =>
            new(ColumnX(column), (_noseMin.y + _noseMax.y) * 0.5f, _noseMax.z - _crush[column]);

        /// <summary>Does this column reach the scenery within reach (m)? Gap: how far off it is now, along its normal.</summary>
        private bool LookAhead(int column, Vector3 toward, float reach, out RaycastHit nearest, out float gap)
        {
            const float halfDepth = 0.05f;
            var half = new Vector3(ColumnWidth * 0.5f, (_noseMax.y - _noseMin.y) * 0.5f - 0.05f, halfDepth);
            Vector3 start = transform.TransformPoint(ColumnFront(column) - new Vector3(0f, 0f, halfDepth)) - toward * CastBack;
            int count = Physics.BoxCastNonAlloc(start, half, toward, _noseHits, transform.rotation, CastBack + reach + Clearance,
                                                crashLayers, QueryTriggerInteraction.Ignore);
            nearest = default;
            gap = 0f;
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _noseHits[i];
                if (hit.rigidbody != null || hit.distance <= 0f) continue;   // something loose (or us), or overlapping at the start
                if (-Vector3.Dot(hit.normal, transform.forward) < MinFacing) continue;
                if (found && hit.distance >= nearest.distance) continue;
                nearest = hit;
                found = true;
            }
            if (found) gap = (nearest.distance - CastBack) * -Vector3.Dot(toward, nearest.normal);
            return found;
        }
    }
}
