using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// One per scene. Draws every tyre mark: each wheel lays a ribbon of quads on the ground, and all ribbons of
    /// one TireMarkStyle share one mesh. Each style keeps at most Max Segments; past that the oldest are reused,
    /// so marks behind you quietly disappear as new ones are laid.
    ///
    /// Purely visual and local: every machine lays its own marks from what it sees, nothing is networked.
    /// Wheels call AddPoint while they're marking and Break when they stop (lift off, stop sliding, change ground).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TireMarkSystem : MonoBehaviour
    {
        [Tooltip("Marks for ground without a GroundSurface (or one with no Tire Marks style): road.")]
        [SerializeField] private TireMarkStyle defaultStyle;

        [Tooltip("Most segments each style keeps before reusing the oldest.")]
        [SerializeField, Min(16)] private int maxSegments = 4000;

        [Tooltip("Metres the marks float above the ground, so they don't flicker into it.")]
        [Unit("m")][SerializeField, Min(0f)] private float lift = 0.02f;

        public static TireMarkSystem Instance { get; private set; }

        public TireMarkStyle DefaultStyle => defaultStyle;

        /// <summary>
        /// One wheel's ribbon in progress. Owned by whoever lays it (one per wheel); start with default.
        /// </summary>
        public struct Trail
        {
            internal bool Active;
            internal TireMarkStyle Style;
            internal Vector3 Point, Left, Right;
            internal float Alpha, V;
        }

        private readonly Dictionary<TireMarkStyle, Batch> _batches = new();
        private readonly HashSet<TireMarkStyle> _warned = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Instance = null;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogError($"[TireMarkSystem] '{name}': there's already one ('{Instance.name}'). Use one per scene. This one is off.", this);
                enabled = false;
                return;
            }
            Instance = this;
            if (defaultStyle == null)
                Debug.LogError($"[TireMarkSystem] '{name}': no Default Style, so ground without a GroundSurface gets no marks.", this);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            foreach (var batch in _batches.Values) batch.Dispose();
            _batches.Clear();
        }

        /// <summary>
        /// Extend a wheel's mark to a new ground point. Starts a new ribbon if the trail isn't active or the style
        /// changed. A segment is only laid once the wheel has moved Segment Length, so call this every frame.
        /// </summary>
        /// <param name="heading">Fallback direction (the wheel's forward) for the very first point.</param>
        /// <param name="widthScale">1 = the style's width; more when smearing sideways.</param>
        /// <param name="alpha">0..1, how strongly this point is marked.</param>
        public void AddPoint(TireMarkStyle style, ref Trail trail, Vector3 point, Vector3 normal, Vector3 heading,
                             float widthScale, float alpha)
        {
            if (style == null || !enabled) { Break(ref trail); return; }
            Batch batch = GetBatch(style);
            if (batch == null) { Break(ref trail); return; }

            point += normal * lift;

            if (!trail.Active || trail.Style != style)
            {
                // New ribbon: the first edge has no alpha, so it fades in instead of starting square.
                Edges(point, normal, heading, style.width * widthScale, out trail.Left, out trail.Right);
                trail.Active = true;
                trail.Style = style;
                trail.Point = point;
                trail.Alpha = 0f;
                trail.V = 0f;
                return;
            }

            Vector3 step = point - trail.Point;
            float distance = step.magnitude;
            if (distance < style.segmentLength) return;
            if (distance > style.segmentLength * 8f)
            {
                // Jumped (teleport, big hitch): don't stretch a segment across the gap.
                Break(ref trail);
                AddPoint(style, ref trail, point - normal * lift, normal, heading, widthScale, alpha);
                return;
            }

            Edges(point, normal, step / distance, style.width * widthScale, out Vector3 left, out Vector3 right);
            float v = trail.V + distance / (style.width * widthScale) / style.tiling;
            batch.AddQuad(trail.Left, trail.Right, left, right, normal, trail.Alpha, alpha, trail.V, v, style.color);

            trail.Point = point;
            trail.Left = left;
            trail.Right = right;
            trail.Alpha = alpha;
            trail.V = v;
        }

        /// <summary>End a wheel's ribbon (it lifted off, stopped marking, or changed ground).</summary>
        public void Break(ref Trail trail) => trail.Active = false;

        private void LateUpdate()
        {
            foreach (var batch in _batches.Values) batch.Upload();
        }

        private Batch GetBatch(TireMarkStyle style)
        {
            if (_batches.TryGetValue(style, out var batch)) return batch;
            if (style.material == null)
            {
                if (_warned.Add(style))
                    Debug.LogError($"[TireMarkSystem] Tire Mark Style '{style.name}' has no Material, so it draws no marks.", style);
                _batches[style] = null;
                return null;
            }
            batch = new Batch(style, maxSegments, transform);
            _batches[style] = batch;
            return batch;
        }

        private static void Edges(Vector3 point, Vector3 normal, Vector3 direction, float width, out Vector3 left, out Vector3 right)
        {
            Vector3 along = Vector3.ProjectOnPlane(direction, normal);
            if (along.sqrMagnitude < 1e-6f) along = Vector3.ProjectOnPlane(Vector3.forward, normal);
            Vector3 side = Vector3.Cross(normal, along.normalized) * (width * 0.5f);
            left = point - side;
            right = point + side;
        }

        // ============================================================
        // One style's mesh: a ring buffer of independent quads.
        // ============================================================

        private sealed class Batch
        {
            private readonly GameObject _object;
            private readonly Mesh _mesh;
            private readonly Vector3[] _vertices;
            private readonly Vector3[] _normals;
            private readonly Color32[] _colors;
            private readonly Vector2[] _uvs;
            private readonly int _capacity;
            private int _next;
            private bool _dirty;

            public Batch(TireMarkStyle style, int capacity, Transform parent)
            {
                _capacity = capacity;
                int count = capacity * 4;
                _vertices = new Vector3[count];
                _normals = new Vector3[count];
                _colors = new Color32[count];
                _uvs = new Vector2[count];
                var triangles = new int[capacity * 6];
                for (int q = 0; q < capacity; q++)
                {
                    int v = q * 4, t = q * 6;
                    triangles[t] = v; triangles[t + 1] = v + 2; triangles[t + 2] = v + 1;
                    triangles[t + 3] = v + 1; triangles[t + 4] = v + 2; triangles[t + 5] = v + 3;
                }

                _mesh = new Mesh { name = $"Tire Marks ({style.name})", indexFormat = IndexFormat.UInt32 };
                _mesh.MarkDynamic();
                _mesh.vertices = _vertices;
                _mesh.normals = _normals;
                _mesh.colors32 = _colors;
                _mesh.uv = _uvs;
                _mesh.triangles = triangles;
                // Marks are laid anywhere, so never cull the whole batch.
                _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);

                // World space: the object sits at the origin, unrotated, under the system.
                _object = new GameObject($"Tire Marks ({style.name})");
                _object.transform.SetParent(parent, false);
                _object.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                _object.transform.localScale = Vector3.one;
                _object.AddComponent<MeshFilter>().sharedMesh = _mesh;
                var renderer = _object.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = style.material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }

            public void AddQuad(Vector3 fromLeft, Vector3 fromRight, Vector3 toLeft, Vector3 toRight, Vector3 normal,
                                float fromAlpha, float toAlpha, float fromV, float toV, Color color)
            {
                int i = _next * 4;
                Transform t = _object.transform;   // in case the system object isn't at the origin
                _vertices[i] = t.InverseTransformPoint(fromLeft);
                _vertices[i + 1] = t.InverseTransformPoint(fromRight);
                _vertices[i + 2] = t.InverseTransformPoint(toLeft);
                _vertices[i + 3] = t.InverseTransformPoint(toRight);
                Vector3 n = t.InverseTransformDirection(normal);
                _normals[i] = _normals[i + 1] = _normals[i + 2] = _normals[i + 3] = n;

                Color32 from = color; from.a = (byte)(Mathf.Clamp01(fromAlpha * color.a) * 255f);
                Color32 to = color; to.a = (byte)(Mathf.Clamp01(toAlpha * color.a) * 255f);
                _colors[i] = _colors[i + 1] = from;
                _colors[i + 2] = _colors[i + 3] = to;

                _uvs[i] = new Vector2(0f, fromV);
                _uvs[i + 1] = new Vector2(1f, fromV);
                _uvs[i + 2] = new Vector2(0f, toV);
                _uvs[i + 3] = new Vector2(1f, toV);

                _next = (_next + 1) % _capacity;
                _dirty = true;
            }

            public void Upload()
            {
                if (!_dirty) return;
                _dirty = false;
                _mesh.vertices = _vertices;
                _mesh.normals = _normals;
                _mesh.colors32 = _colors;
                _mesh.uv = _uvs;
            }

            public void Dispose()
            {
                if (_mesh != null) Object.Destroy(_mesh);
                if (_object != null) Object.Destroy(_object);
            }
        }
    }
}
