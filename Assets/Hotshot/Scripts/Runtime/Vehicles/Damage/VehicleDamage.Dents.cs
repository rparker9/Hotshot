using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Dents, EVERY MACHINE: bends the body meshes to match the dent list. Visual only; colliders don't change.
    ///
    /// Each rebuild starts from the original mesh and applies every dent, so the result depends only on the dent
    /// list: every machine, and a player who joins late, sees the same shape. For each vertex and each dent:
    ///   push = dent.Direction × dent.Depth × falloff × crumple
    ///   falloff = 1 across the dent's flat middle (its length and width: what hit), then smoothstep to 0 over its radius
    ///   crumple = noise from the vertex's position, so dents look creased rather than perfectly round
    /// Then the crumple zone folds the nose (VehicleDamage.Crumple.cs).
    /// Vertices at the same position (split for flat shading or UVs) always move together, so the mesh never tears.
    ///
    /// It also writes how far each vertex was pushed (0..1 of Max Push) into the mesh's UV3 channel (x). The body
    /// damage shader reads it to chip the paint around dents.
    ///
    /// Requires: the body meshes' import setting Read/Write enabled. The body must not move relative to the
    /// vehicle root at runtime (no opening doors yet): each mesh's place on the root is measured once.
    /// </summary>
    public sealed partial class VehicleDamage
    {
        [Header("Dents: the body")]
        [Tooltip("The body meshes that dent. Not the wheels or tyres (they spin).")]
        [SerializeField] private MeshFilter[] bodyMeshes = new MeshFilter[0];

        [Tooltip("Furthest any vertex can be pushed (m), however many dents overlap")]
        [Unit("m")][SerializeField, Min(0f)] private float maxPush = 0.3f;

        [Tooltip("How uneven dents are: 0 = smooth round dents, 1 = very creased")]
        [SerializeField, Range(0f, 1f)] private float crumple = 0.4f;

        [Tooltip("Size of the creases (m): smaller = finer wrinkles")]
        [Unit("m")][SerializeField, Min(0.01f)] private float creaseSize = 0.15f;

        private sealed class Part
        {
            public MeshFilter Filter;
            public Mesh Mesh;                // our own copy, so the asset is never changed
            public Vector3[] Original;       // mesh-local
            public Vector3[] OriginalNormals;
            public Vector3[] RootPositions;  // the same vertices, root-local
            public Vector3[] Deformed;       // mesh-local, written each rebuild
            public Vector2[] Damage;         // UV3: x = push 0..1, written each rebuild
            public Matrix4x4 RootToMesh;
        }

        private Part[] _parts = new Part[0];
        private bool _dentsDirty;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        /// <summary>Awake: copy the body meshes so they can be bent.</summary>
        private void InitDents()
        {
            if (bodyMeshes.Length == 0)
                Debug.LogError($"[VehicleDamage] {name}: no Body Meshes assigned, so nothing will dent.", this);

            var parts = new System.Collections.Generic.List<Part>();
            foreach (MeshFilter filter in bodyMeshes)
            {
                Part part = MakePart(filter, transform);
                if (part != null) parts.Add(part);
            }
            _parts = parts.ToArray();

            DentsChanged += () => _dentsDirty = true;
        }

        private void DestroyDents()
        {
            foreach (Part part in _parts)
                if (part.Mesh != null) Destroy(part.Mesh);
        }

        /// <summary>Every frame: rebuild the body at most once, however many dents changed.</summary>
        private void PresentDents()
        {
            if (!_dentsDirty) return;
            _dentsDirty = false;
            RebuildDents();
        }

        private Part MakePart(MeshFilter filter, Transform root)
        {
            if (filter == null)
            {
                Debug.LogError($"[VehicleDamage] {name}: a Body Meshes element is empty.", this);
                return null;
            }

            Mesh source = filter.sharedMesh;
            if (source == null)
            {
                Debug.LogError($"[VehicleDamage] {filter.name}: no mesh.", filter);
                return null;
            }
            if (!source.isReadable)
            {
                Debug.LogError($"[VehicleDamage] {filter.name}: mesh '{source.name}' isn't readable. " +
                               "Turn on Read/Write in its model's import settings.", filter);
                return null;
            }

            Mesh copy = Instantiate(source);
            copy.name = source.name + " (dented)";
            copy.MarkDynamic();
            filter.sharedMesh = copy;

            Matrix4x4 meshToRoot = root.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            Vector3[] original = copy.vertices;
            var rootPositions = new Vector3[original.Length];
            for (int i = 0; i < original.Length; i++)
                rootPositions[i] = meshToRoot.MultiplyPoint3x4(original[i]);

            return new Part
            {
                Filter = filter,
                Mesh = copy,
                Original = original,
                OriginalNormals = copy.normals,
                RootPositions = rootPositions,
                Deformed = new Vector3[original.Length],
                Damage = new Vector2[original.Length],
                RootToMesh = meshToRoot.inverse,
            };
        }

        // ============================================================
        // DEFORMING
        // ============================================================

        private void RebuildDents()
        {
            var dents = _dents;
            int count = dents.Count;

            // Copy once: reading a NetworkList element by element inside the vertex loop is slower.
            var list = new VehicleDent[count];
            for (int d = 0; d < count; d++) list[d] = dents[d];

            float maxPushSqr = maxPush * maxPush;
            float toDamage = maxPush > 0f ? 1f / maxPush : 0f;

            foreach (Part part in _parts)
            {
                for (int v = 0; v < part.Original.Length; v++)
                {
                    Vector3 p = part.RootPositions[v];
                    Vector3 push = Vector3.zero;

                    for (int d = 0; d < count; d++)
                    {
                        VehicleDent dent = list[d];
                        float distance = Mathf.Max(0f, (p - dent.Point - NearestOnLength(p - dent.Point, dent.HalfLength)).magnitude - dent.HalfWidth);
                        if (distance >= dent.Radius) continue;

                        float t = 1f - distance / dent.Radius;
                        float falloff = t * t * (3f - 2f * t);
                        push += dent.Direction * (dent.Depth * falloff);
                    }

                    Vector3 fold = FoldOffset(p);
                    if (push != Vector3.zero || fold != Vector3.zero)
                    {
                        push *= 1f + crumple * Crease(p);
                        if (push.sqrMagnitude > maxPushSqr) push = push.normalized * maxPush;
                        part.Deformed[v] = part.Original[v] + part.RootToMesh.MultiplyVector(push + fold);
                        float folded = maxCrush > 0f ? -fold.z / maxCrush * CrushedPaint : 0f;
                        part.Damage[v] = new Vector2(Mathf.Clamp01(Mathf.Max(push.magnitude * toDamage, folded)), 0f);
                    }
                    else
                    {
                        part.Deformed[v] = part.Original[v];
                        part.Damage[v] = Vector2.zero;
                    }
                }

                part.Mesh.vertices = part.Deformed;
                part.Mesh.SetUVs(3, part.Damage);
                // No dents: the model's own normals, exactly as imported. Dented: shading follows the new shape.
                if (count == 0 && NoseCrush <= 0f) part.Mesh.normals = part.OriginalNormals;
                else part.Mesh.RecalculateNormals();
                part.Mesh.RecalculateBounds();
            }
        }

        /// <summary>The point nearest to offset on the line from -halfLength to +halfLength.</summary>
        public static Vector3 NearestOnLength(Vector3 offset, Vector3 halfLength)
        {
            float square = halfLength.sqrMagnitude;
            return square < 1e-6f ? Vector3.zero : halfLength * Mathf.Clamp(Vector3.Dot(offset, halfLength) / square, -1f, 1f);
        }

        /// <summary>-1..1 noise from a root-local position: the same on every machine.</summary>
        private float Crease(Vector3 p)
        {
            float s = 1f / creaseSize;
            float a = Mathf.PerlinNoise(p.x * s + 13.1f, p.z * s + 7.3f);
            float b = Mathf.PerlinNoise(p.y * s + 3.7f, p.x * s + 29.9f);
            return (a + b) - 1f;
        }
    }
}
