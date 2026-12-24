using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>A tube along a line of points, rebuilt every frame. Points are in the mesh's local space.</summary>
    public sealed class TubeMesh
    {
        private const int Sides = 8;

        private readonly int _rings;
        private readonly Vector3[] _vertices;
        private readonly Vector3[] _normals;

        public Mesh Mesh { get; }

        public TubeMesh(int rings)
        {
            _rings = rings;
            _vertices = new Vector3[rings * Sides];
            _normals = new Vector3[rings * Sides];

            // The triangles never change, only the vertices move.
            var triangles = new int[(rings - 1) * Sides * 6];
            int i = 0;
            for (int ring = 0; ring < rings - 1; ring++)
            {
                for (int side = 0; side < Sides; side++)
                {
                    int next = (side + 1) % Sides;
                    int a = ring * Sides + side, b = ring * Sides + next;
                    int c = a + Sides, d = b + Sides;
                    triangles[i++] = a; triangles[i++] = b; triangles[i++] = c;
                    triangles[i++] = b; triangles[i++] = d; triangles[i++] = c;
                }
            }

            Mesh = new Mesh { name = "Claimant Tube" };
            Mesh.MarkDynamic();
            Mesh.SetVertices(_vertices);
            Mesh.SetTriangles(triangles, 0);
        }

        public void Set(Vector3[] points, float[] radii)
        {
            Vector3 across = Vector3.right;
            for (int ring = 0; ring < _rings; ring++)
            {
                Vector3 before = points[Mathf.Max(ring - 1, 0)];
                Vector3 after = points[Mathf.Min(ring + 1, _rings - 1)];
                Vector3 along = (after - before).normalized;

                // Carry the last ring's direction forward, so the tube doesn't twist.
                Vector3 flat = Vector3.ProjectOnPlane(across, along);
                if (flat.sqrMagnitude < 1e-4f) flat = Vector3.ProjectOnPlane(Vector3.up, along);
                across = flat.normalized;
                Vector3 up = Vector3.Cross(along, across);

                for (int side = 0; side < Sides; side++)
                {
                    float angle = side * 2f * Mathf.PI / Sides;
                    Vector3 normal = across * Mathf.Cos(angle) + up * Mathf.Sin(angle);
                    _normals[ring * Sides + side] = normal;
                    _vertices[ring * Sides + side] = points[ring] + normal * radii[ring];
                }
            }

            Mesh.SetVertices(_vertices);
            Mesh.SetNormals(_normals);
            Mesh.RecalculateBounds();
        }
    }
}