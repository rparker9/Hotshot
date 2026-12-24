using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.Level
{
    /// <summary>
    /// Everything ground cover asks about a point of the finished ground, in one place: its height
    /// and slope (from the carved terrain heights, so cover sits on the ground the player sees),
    /// which zones it's in, how far it is from roads, water and places.
    ///
    /// Positions are world (x, z) in metres as Vector2s, the same as PlanToWorld's. Nothing here
    /// touches Unity objects, so the foliage pass can read it from several threads.
    /// </summary>
    public sealed class CoverSurvey
    {
        const float RoadBucket = 16f;       // metres: road samples are filed into squares this size

        public readonly LevelPlan Plan;
        public readonly float SizeX, SizeZ;

        readonly TerrainHeights heights;
        readonly float roadHalfWidth;
        readonly Dictionary<Vector2Int, List<Vector2>> roadBuckets = new();
        readonly float[] roadDistance;      // coarse: metres to the nearest road, per plan cell
        readonly List<(Vector2 centre, float radius)> places = new();

        public CoverSurvey(LevelPlan plan, TerrainHeights heights, IReadOnlyList<RoadShape> roads, BuildSettings build)
        {
            Plan = plan;
            this.heights = heights;
            SizeX = heights.SizeX;
            SizeZ = heights.SizeZ;
            roadHalfWidth = build.roadWidth * 0.5f;

            foreach (var road in roads)
            foreach (var point in road.Points)
            {
                var flat = new Vector2(point.x, point.z);
                var key = Bucket(flat);
                if (!roadBuckets.TryGetValue(key, out var list)) roadBuckets[key] = list = new List<Vector2>();
                list.Add(flat);
            }
            roadDistance = CoarseRoadDistance(plan, roads);

            foreach (var place in plan.Places)
            {
                var size = LevelBuilder.PlaceMarkerSize(place.Kind);
                float radius = 0.5f * new Vector2(size.x, size.z).magnitude;
                places.Add((plan.WorldXZ(place.Cell), radius));
            }
        }

        // ---------- ground ----------

        public bool InLevel(Vector2 world) => world.x >= 0f && world.y >= 0f && world.x <= SizeX && world.y <= SizeZ;

        /// <summary>Ground height in metres (the carved terrain), between heightmap samples by straight-line blend.</summary>
        public float Height(Vector2 world)
        {
            var h = heights.Heights;
            int last = heights.Resolution - 1;
            float cx = Mathf.Clamp(world.x / heights.StepX, 0f, last), rz = Mathf.Clamp(world.y / heights.StepZ, 0f, last);
            int c0 = Mathf.Min((int)cx, last - 1), r0 = Mathf.Min((int)rz, last - 1);
            float tx = cx - c0, tz = rz - r0;
            float south = Mathf.Lerp(h[r0, c0], h[r0, c0 + 1], tx);
            float north = Mathf.Lerp(h[r0 + 1, c0], h[r0 + 1, c0 + 1], tx);
            return Mathf.Lerp(south, north, tz);
        }

        /// <summary>The ground's up direction, from the heights either side.</summary>
        public Vector3 Normal(Vector2 world)
        {
            float sx = heights.StepX, sz = heights.StepZ;
            float dx = Height(world + new Vector2(sx, 0f)) - Height(world - new Vector2(sx, 0f));
            float dz = Height(world + new Vector2(0f, sz)) - Height(world - new Vector2(0f, sz));
            return new Vector3(-dx / (2f * sx), 1f, -dz / (2f * sz)).normalized;
        }

        /// <summary>Rise over run.</summary>
        public float Slope(Vector2 world)
        {
            var n = Normal(world);
            return Mathf.Sqrt(n.x * n.x + n.z * n.z) / Mathf.Max(1e-4f, n.y);
        }

        /// <summary>Metres above the water line (negative = under water). Infinite when the level has no water.</summary>
        public float AboveWater(Vector2 world) => Plan.HasWater ? Height(world) - Plan.WaterHeight : float.PositiveInfinity;

        // ---------- zones ----------

        /// <summary>
        /// How much of each zone is at a point, adding up to 1: the four plan cells around it, by how
        /// near each is. The same blend the ground paint uses, so cover follows the paint.
        /// </summary>
        public void ZoneWeights(Vector2 world, float[] weights)
        {
            System.Array.Clear(weights, 0, weights.Length);
            var cell = world / Plan.CellSize;
            int x0 = Mathf.Clamp((int)cell.x, 0, Plan.CellsX - 2), y0 = Mathf.Clamp((int)cell.y, 0, Plan.CellsY - 2);
            float tx = Mathf.Clamp01(cell.x - x0), ty = Mathf.Clamp01(cell.y - y0);

            weights[Plan.Zone[Plan.Index(new Vector2Int(x0, y0))]] += (1f - tx) * (1f - ty);
            weights[Plan.Zone[Plan.Index(new Vector2Int(x0 + 1, y0))]] += tx * (1f - ty);
            weights[Plan.Zone[Plan.Index(new Vector2Int(x0, y0 + 1))]] += (1f - tx) * ty;
            weights[Plan.Zone[Plan.Index(new Vector2Int(x0 + 1, y0 + 1))]] += tx * ty;
        }

        // ---------- roads ----------

        /// <summary>Whether a point is within <paramref name="edgeDistance"/> metres of a road's edge (or on it). Exact to the road's 2 m samples.</summary>
        public bool NearRoad(Vector2 world, float edgeDistance)
        {
            float reach = edgeDistance + roadHalfWidth;
            float reachSqr = reach * reach;
            int buckets = Mathf.CeilToInt(reach / RoadBucket);
            var middle = Bucket(world);
            for (int dz = -buckets; dz <= buckets; dz++)
            for (int dx = -buckets; dx <= buckets; dx++)
            {
                if (!roadBuckets.TryGetValue(new Vector2Int(middle.x + dx, middle.y + dz), out var list)) continue;
                foreach (var point in list)
                    if ((point - world).sqrMagnitude <= reachSqr) return true;
            }
            return false;
        }

        /// <summary>Roughly how far a point is from the nearest road, in metres (to within a plan cell). For thinning, not clearance.</summary>
        public float FromRoadRoughly(Vector2 world) =>
            PlanGrid.Bilinear(roadDistance, Plan.CellsX, Plan.CellsY, world / Plan.CellSize);

        // ---------- places ----------

        /// <summary>Whether a point is within <paramref name="margin"/> metres of a place's footprint.</summary>
        public bool NearPlace(Vector2 world, float margin)
        {
            foreach (var (centre, radius) in places)
            {
                float reach = radius + margin;
                if ((centre - world).sqrMagnitude < reach * reach) return true;
            }
            return false;
        }

        // ---------- helpers ----------

        static Vector2Int Bucket(Vector2 point) =>
            new(Mathf.FloorToInt(point.x / RoadBucket), Mathf.FloorToInt(point.y / RoadBucket));

        /// <summary>
        /// Distance from every plan cell to the nearest road: cells a road passes through are 0, the
        /// rest a chamfer distance (two sweeps, steps of 1 and √2 cells). Off by a few percent at most.
        /// </summary>
        static float[] CoarseRoadDistance(LevelPlan plan, IReadOnlyList<RoadShape> roads)
        {
            int w = plan.CellsX, h = plan.CellsY;
            var d = new float[w * h];
            for (int i = 0; i < d.Length; i++) d[i] = float.MaxValue;

            foreach (var road in roads)
            foreach (var point in road.Points)
            {
                int x = Mathf.Clamp(Mathf.RoundToInt(point.x / plan.CellSize), 0, w - 1);
                int y = Mathf.Clamp(Mathf.RoundToInt(point.z / plan.CellSize), 0, h - 1);
                d[y * w + x] = 0f;
            }

            const float Straight = 1f, Diagonal = 1.41421356f;
            void Relax(int i, int x, int y, float step)
            {
                if (x < 0 || y < 0 || x >= w || y >= h) return;
                float via = d[y * w + x] + step;
                if (via < d[i]) d[i] = via;
            }

            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                Relax(i, x - 1, y, Straight);
                Relax(i, x, y - 1, Straight);
                Relax(i, x - 1, y - 1, Diagonal);
                Relax(i, x + 1, y - 1, Diagonal);
            }
            for (int y = h - 1; y >= 0; y--)
            for (int x = w - 1; x >= 0; x--)
            {
                int i = y * w + x;
                Relax(i, x + 1, y, Straight);
                Relax(i, x, y + 1, Straight);
                Relax(i, x + 1, y + 1, Diagonal);
                Relax(i, x - 1, y + 1, Diagonal);
            }

            for (int i = 0; i < d.Length; i++) d[i] = d[i] == float.MaxValue ? float.MaxValue : d[i] * plan.CellSize;
            return d;
        }
    }
}
