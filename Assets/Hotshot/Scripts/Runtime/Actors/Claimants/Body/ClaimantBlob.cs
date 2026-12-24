using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Looks, every machine: the knot as one fleshy surface instead of separate lump spheres, with the tentacles growing
    /// out of it. One sphere mesh (an icosphere) per claimant, reshaped every frame:
    ///  - each vertex goes out along its direction from the knot's centre to where the surface is;
    ///  - the surface is a smooth union of the lumps (soft creases where they meet, not spheres cutting into each other)
    ///    and a bulge for each tentacle's base, so the body swells up into every tentacle;
    ///  - normals are recalculated, and the claimant shader does the rest (veins, rim, breathing).
    /// This works because the body is star-shaped: the lumps all overlap its centre (their springs keep them within
    /// half the knot's radius), so every direction out from the centre crosses the surface once.
    /// </summary>
    public sealed class ClaimantBlob
    {
        private readonly GameObject _view;
        private readonly Mesh _mesh;
        private readonly Vector3[] _directions;   // unit, one per vertex
        private readonly Vector3[] _vertices;
        private readonly float[] _candidates = new float[64];

        /// <param name="subdivisions">Icosphere detail: 3 = 642 vertices.</param>
        public ClaimantBlob(Transform parent, Material material, int subdivisions = 3)
        {
            BuildIcosphere(subdivisions, out _directions, out int[] triangles);
            _vertices = new Vector3[_directions.Length];
            for (int i = 0; i < _directions.Length; i++) _vertices[i] = _directions[i] * 0.5f;

            _mesh = new Mesh { name = "Claimant Body" };
            _mesh.MarkDynamic();
            _mesh.SetVertices(_vertices);
            _mesh.SetTriangles(triangles, 0);
            _mesh.RecalculateNormals();
            _mesh.RecalculateBounds();

            _view = new GameObject("Body");
            _view.transform.SetParent(parent, false);
            _view.AddComponent<MeshFilter>().sharedMesh = _mesh;
            MeshRenderer renderer = _view.AddComponent<MeshRenderer>();
            if (material != null) renderer.sharedMaterial = material;
        }

        /// <summary>
        /// Reshape it (in the parent's space, centred on the knot).
        /// </summary>
        /// <param name="lumpCenters">Each lump's centre.</param>
        /// <param name="lumpRadii">Each lump's radius (m).</param>
        /// <param name="lumpCount">How many of the lump arrays to use.</param>
        /// <param name="bulgeDirections">Each tentacle's direction out of the knot (unit).</param>
        /// <param name="bulgeAmounts">How far each bulge stands out (m); 0 = none (a tentacle that isn't there).</param>
        /// <param name="bulgeCos">Each bulge's width, as the cosine of its half-angle.</param>
        /// <param name="bulgeCount">How many of the bulge arrays to use.</param>
        /// <param name="bulgeBase">How far out the bulges start (m): inside the lumps, so they blend in.</param>
        /// <param name="smoothing">How soft the creases are (m): larger = blobbier.</param>
        public void Shape(Vector3[] lumpCenters, float[] lumpRadii, int lumpCount,
                          Vector3[] bulgeDirections, float[] bulgeAmounts, float[] bulgeCos, int bulgeCount,
                          float bulgeBase, float smoothing)
        {
            float k = Mathf.Max(smoothing, 1e-4f);
            for (int v = 0; v < _directions.Length; v++)
            {
                Vector3 d = _directions[v];
                int n = 0;

                // Lumps: where a ray from the centre along d leaves each sphere (or, missing it, a value that falls
                // away smoothly, so the union has no seams).
                for (int i = 0; i < lumpCount && n < _candidates.Length; i++)
                {
                    Vector3 c = lumpCenters[i];
                    float r = lumpRadii[i];
                    float along = Vector3.Dot(c, d);
                    float disc = r * r - (c.sqrMagnitude - along * along);
                    _candidates[n++] = disc >= 0f ? along + Mathf.Sqrt(disc) : along - Mathf.Sqrt(-disc);
                }

                // Bulges: a smooth cone toward each tentacle.
                for (int j = 0; j < bulgeCount && n < _candidates.Length; j++)
                {
                    float amount = bulgeAmounts[j];
                    if (amount <= 0f) continue;
                    float cos = Vector3.Dot(d, bulgeDirections[j]);
                    float width = bulgeCos[j];
                    if (cos <= width) continue;
                    float w = (cos - width) / (1f - width);
                    _candidates[n++] = bulgeBase + amount * w * w * (3f - 2f * w);
                }

                _vertices[v] = d * SmoothMax(_candidates, n, k);
            }

            _mesh.SetVertices(_vertices);
            _mesh.RecalculateNormals();
            _mesh.RecalculateBounds();
        }

        public void Show(bool shown) => _view.SetActive(shown);

        public void Destroy()
        {
            if (_view != null) Object.Destroy(_view);
            if (_mesh != null) Object.Destroy(_mesh);
        }

        /// <summary>A soft maximum (log-sum-exp): equal to the largest when one dominates, rounded where they're close.</summary>
        private static float SmoothMax(float[] values, int count, float k)
        {
            if (count == 0) return 0f;
            float max = values[0];
            for (int i = 1; i < count; i++) if (values[i] > max) max = values[i];
            float sum = 0f;
            for (int i = 0; i < count; i++) sum += Mathf.Exp((values[i] - max) / k);
            return max + k * Mathf.Log(sum);
        }

        // ============================================================
        // ICOSPHERE
        // ============================================================

        private static void BuildIcosphere(int subdivisions, out Vector3[] directions, out int[] triangles)
        {
            float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
            var points = new List<Vector3>
            {
                new(-1, t, 0), new(1, t, 0), new(-1, -t, 0), new(1, -t, 0),
                new(0, -1, t), new(0, 1, t), new(0, -1, -t), new(0, 1, -t),
                new(t, 0, -1), new(t, 0, 1), new(-t, 0, -1), new(-t, 0, 1),
            };
            for (int i = 0; i < points.Count; i++) points[i] = points[i].normalized;

            var faces = new List<int>
            {
                0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11,
                1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
                3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9,
                4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
            };

            var midpoints = new Dictionary<long, int>();
            int Midpoint(int i0, int i1)
            {
                long key = i0 < i1 ? ((long)i0 << 32) | (uint)i1 : ((long)i1 << 32) | (uint)i0;
                if (midpoints.TryGetValue(key, out int index)) return index;
                points.Add(((points[i0] + points[i1]) * 0.5f).normalized);
                index = points.Count - 1;
                midpoints[key] = index;
                return index;
            }

            for (int s = 0; s < subdivisions; s++)
            {
                var next = new List<int>(faces.Count * 4);
                for (int f = 0; f < faces.Count; f += 3)
                {
                    int a = faces[f], b = faces[f + 1], c = faces[f + 2];
                    int ab = Midpoint(a, b), bc = Midpoint(b, c), ca = Midpoint(c, a);
                    next.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
                }
                faces = next;
            }

            // Unity draws a face's front where Cross(b - a, c - a) points (that's also how RecalculateNormals works out
            // normals): make every face point outward.
            for (int f = 0; f < faces.Count; f += 3)
            {
                Vector3 pa = points[faces[f]], pb = points[faces[f + 1]], pc = points[faces[f + 2]];
                if (Vector3.Dot(Vector3.Cross(pb - pa, pc - pa), pa + pb + pc) < 0f)
                    (faces[f + 1], faces[f + 2]) = (faces[f + 2], faces[f + 1]);
            }

            directions = points.ToArray();
            triangles = faces.ToArray();
        }
    }
}
