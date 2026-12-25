using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// Builds a SurfaceGridData from the static colliders inside a SurfaceGrid's box. Called by the editor's Bake button.
    ///  1. Solid: every cell overlapping a STATIC collider (no Rigidbody) on the grid's Solid Layers, and every cell
    ///     reaching below an active Terrain's surface (on those layers). Things that move (vehicles, crates, people)
    ///     aren't part of the place, so they aren't in the grid. A mesh's walls lying right between two cells touch
    ///     neither, so those are found with rays, and the cell behind the wall is solid (AddWallsBetweenCells).
    ///  2. Distance: how far each empty cell is from the nearest solid one (cells, counting diagonals).
    ///  3. Nodes: empty cells touching solid (distance 1).
    ///  4. Clearance: from each node, how far open space runs straight out from its surface.
    ///  5. Steps: crawl to every neighbouring node (26 around) unless the step would cut through a solid corner, as a
    ///     bit each; drops from a node with open air below to the next node underneath, within Max Drop.
    /// </summary>
    public static class SurfaceGridBaker
    {
        public const byte MaxClearance = 15;

        /// <summary>Progress callback: (0..1, what it's doing). Return true to cancel.</summary>
        public delegate bool Progress(float done, string doing);

        public static bool Bake(SurfaceGrid grid, SurfaceGridData data, Progress progress, out string error)
        {
            error = null;
            float cell = Mathf.Max(grid.CellSize, 0.05f);
            Vector3Int n = Vector3Int.CeilToInt(grid.Size / cell);
            n = Vector3Int.Max(n, Vector3Int.one);
            int max = SurfaceGridData.MaxCellsPerAxis;
            if (n.x > max || n.y > max || n.z > max)
            {
                error = $"{n.x} × {n.y} × {n.z} cells: at most {max} along any axis. Make the box smaller or the cells bigger.";
                return false;
            }
            long total = (long)n.x * n.y * n.z;
            if (total > 32_000_000)
            {
                error = $"{total:N0} cells is too many to bake (32 million at most). Make the box smaller or the cells bigger.";
                return false;
            }

            var timer = System.Diagnostics.Stopwatch.StartNew();
            Physics.SyncTransforms();

            // ---- 1. Solid ----
            var solid = new bool[total];
            var overlaps = new Collider[16];
            Vector3 half = Vector3.one * (cell * 0.5f * 0.98f);
            Vector3 touching = Vector3.one * (cell * 0.5f * 1.02f);
            var besideWalls = new List<Vector3Int>();   // empty, but something static is right at its edge
            Quaternion rotation = grid.transform.rotation;
            for (int y = 0; y < n.y; y++)
            {
                if (progress != null && progress(0.8f * y / n.y, $"Finding solid cells (layer {y + 1} of {n.y})"))
                {
                    error = "Cancelled.";
                    return false;
                }
                for (int z = 0; z < n.z; z++)
                for (int x = 0; x < n.x; x++)
                {
                    Vector3 centre = grid.transform.TransformPoint(grid.CellCentreLocal(new Vector3Int(x, y, z), cell));
                    if (TouchesPlace(centre, half, overlaps, rotation, grid.SolidLayers)) solid[Index(x, y, z, n)] = true;
                    else if (TouchesPlace(centre, touching, overlaps, rotation, grid.SolidLayers)) besideWalls.Add(new Vector3Int(x, y, z));
                }
            }
            AddWallsBetweenCells(grid, cell, n, besideWalls, solid);

            // Terrains: overlap tests aren't reliable against a heightfield, so ask each terrain directly. Every
            // cell that reaches below its surface is solid (the ground, and everything under it).
            foreach (Terrain terrain in Terrain.activeTerrains)
            {
                if (terrain == null || terrain.terrainData == null) continue;
                if ((grid.SolidLayers & (1 << terrain.gameObject.layer)) == 0) continue;
                Vector3 origin = terrain.GetPosition(), extent = terrain.terrainData.size;
                for (int y = 0; y < n.y; y++)
                    for (int z = 0; z < n.z; z++)
                        for (int x = 0; x < n.x; x++)
                        {
                            Vector3 centre = grid.transform.TransformPoint(grid.CellCentreLocal(new Vector3Int(x, y, z), cell));
                            Vector3 onTerrain = centre - origin;
                            if (onTerrain.x < 0f || onTerrain.z < 0f || onTerrain.x > extent.x || onTerrain.z > extent.z) continue;
                            float ground = origin.y + terrain.SampleHeight(centre);
                            if (centre.y - cell * 0.5f < ground) solid[Index(x, y, z, n)] = true;
                        }
            }

            // ---- 2. Distance from solid (26 around: a cell touching a solid corner counts as 1) ----
            progress?.Invoke(0.82f, "Measuring open space");
            var distance = new byte[total];
            var queue = new Queue<int>();
            for (int i = 0; i < total; i++)
            {
                if (!solid[i]) continue;
                distance[i] = 0;
                queue.Enqueue(i);
            }
            var seen = new bool[total];
            foreach (int i in queue) seen[i] = true;
            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                if (distance[i] >= MaxClearance) continue;
                Vector3Int c = Cell(i, n);
                foreach (Vector3Int d in Around)
                {
                    Vector3Int o = c + d;
                    if (!Inside(o, n)) continue;
                    int j = Index(o.x, o.y, o.z, n);
                    if (seen[j]) continue;
                    seen[j] = true;
                    distance[j] = (byte)(distance[i] + 1);
                    queue.Enqueue(j);
                }
            }
            // Cells nothing reached are further than the cap (or there's no solid at all).
            for (int i = 0; i < total; i++) if (!seen[i]) distance[i] = MaxClearance;

            // ---- 3. Nodes ----
            progress?.Invoke(0.86f, "Finding surfaces");
            var nodes = new List<int>();
            var nodeOf = new int[total];
            for (int i = 0; i < total; i++)
            {
                nodeOf[i] = -1;
                if (solid[i] || distance[i] != 1) continue;
                nodeOf[i] = nodes.Count;
                nodes.Add(i);
            }

            // ---- 4. Clearance ----
            progress?.Invoke(0.9f, "Measuring room at each surface");
            var clearance = new byte[nodes.Count];
            for (int k = 0; k < nodes.Count; k++)
                clearance[k] = ClearanceAt(Cell(nodes[k], n), n, solid, distance);

            // ---- 5. Steps and drops ----
            progress?.Invoke(0.94f, "Linking");
            int maxDrop = Mathf.Max(2, Mathf.RoundToInt(grid.MaxDrop / cell));
            var steps = new int[nodes.Count];
            var dropFrom = new List<int>();
            var dropTo = new List<int>();
            int crawls = 0;
            for (int k = 0; k < nodes.Count; k++)
            {
                Vector3Int c = Cell(nodes[k], n);

                for (int a = 0; a < Around.Length; a++)
                {
                    Vector3Int o = c + Around[a];
                    if (!Inside(o, n)) continue;
                    if (nodeOf[Index(o.x, o.y, o.z, n)] < 0 || !CanStep(c, a, n, solid)) continue;
                    steps[k] |= 1 << a;
                    crawls++;
                }

                // Drop: open air straight below (no node, no solid), so it can let go and fall to the next surface.
                Vector3Int below = c + Vector3Int.down;
                if (!Inside(below, n)) continue;
                int b = Index(below.x, below.y, below.z, n);
                if (solid[b] || nodeOf[b] >= 0) continue;
                for (int fall = 2; fall <= maxDrop; fall++)
                {
                    Vector3Int f = c + Vector3Int.down * fall;
                    if (!Inside(f, n)) break;
                    int fi = Index(f.x, f.y, f.z, n);
                    if (solid[fi]) break;
                    if (nodeOf[fi] < 0) continue;
                    dropFrom.Add(k);
                    dropTo.Add(nodeOf[fi]);
                    break;
                }
            }

            // ---- Store ----
            data.CellSize = cell;
            data.Cells = n;
            data.Nodes = new int[nodes.Count];
            for (int k = 0; k < nodes.Count; k++) data.Nodes[k] = SurfaceGridData.PackCell(Cell(nodes[k], n));
            data.Clearance = clearance;
            data.Steps = steps;
            data.Gates = new byte[nodes.Count];
            data.DropFrom = dropFrom.ToArray();
            data.DropTo = dropTo.ToArray();
            data.ClearLookup();
            data.BakeInfo = $"{System.DateTime.Now:yyyy-MM-dd HH:mm}: {n.x}×{n.y}×{n.z} cells of {cell:0.##} m, " +
                            $"{nodes.Count:N0} nodes, {crawls:N0} crawl steps, {dropFrom.Count:N0} drops, " +
                            $"{timer.Elapsed.TotalSeconds:0.0} s";
            return true;
        }

        // ============================================================
        // HELPERS
        // ============================================================

        /// <summary>Something static on these layers reaches into this box. What moves (a Rigidbody) isn't part of the place.</summary>
        private static bool TouchesPlace(Vector3 centre, Vector3 half, Collider[] overlaps, Quaternion rotation, LayerMask layers)
        {
            int count = Physics.OverlapBoxNonAlloc(centre, half, overlaps, rotation, layers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (overlaps[i].attachedRigidbody == null) return true;
            return false;
        }

        /// <summary>
        /// A mesh is only its surface: a wall lying exactly between two cells (geometry built on whole metres) reaches into
        /// neither, and both would count as open. From each empty cell with something at its edge, rays to the six cells it
        /// shares a side with: one that hits a wall facing it means the cell behind that wall is solid.
        /// </summary>
        private static void AddWallsBetweenCells(SurfaceGrid grid, float cell, Vector3Int n, List<Vector3Int> besideWalls, bool[] solid)
        {
            const float Spread = 0.35f;   // cells from the middle of the side: so a wall covering only part of it is found too
            var hits = new RaycastHit[16];
            foreach (Vector3Int from in besideWalls)
                for (int side = 0; side < 6; side++)
                {
                    int axis = side / 2;
                    Vector3Int step = Vector3Int.zero;
                    step[axis] = side % 2 == 0 ? 1 : -1;
                    Vector3Int to = from + step;
                    if (!Inside(to, n)) continue;
                    int behind = Index(to.x, to.y, to.z, n);
                    if (solid[behind]) continue;

                    Vector3 centre = grid.CellCentreLocal(from, cell);
                    Vector3 way = grid.transform.TransformDirection((Vector3)step);
                    for (int ray = 0; ray < 5 && !solid[behind]; ray++)   // the middle, then towards the four corners
                    {
                        Vector3 offset = Vector3.zero;
                        if (ray > 0)
                        {
                            offset[(axis + 1) % 3] = (ray & 1) == 0 ? Spread : -Spread;
                            offset[(axis + 2) % 3] = ray <= 2 ? Spread : -Spread;
                        }
                        Vector3 start = grid.transform.TransformPoint(centre + offset * cell);
                        int count = Physics.RaycastNonAlloc(start, way, hits, cell, grid.SolidLayers, QueryTriggerInteraction.Ignore);
                        for (int i = 0; i < count; i++)
                            if (hits[i].collider.attachedRigidbody == null) { solid[behind] = true; break; }
                    }
                }
        }

        /// <summary>The 26 cells around one, in the order the grid's step bits use.</summary>
        private static readonly Vector3Int[] Around = SurfaceGridData.Around;

        /// <summary>
        /// For each of the 26 steps, the in-between cells of every order its axis moves can be taken in. A diagonal
        /// step is allowed if at least one order passes only empty cells: it wraps round an edge, never through a corner.
        /// </summary>
        private static readonly Vector3Int[][][] Paths = BuildPaths();

        private static Vector3Int[][][] BuildPaths()
        {
            var paths = new Vector3Int[Around.Length][][];
            for (int a = 0; a < Around.Length; a++)
            {
                Vector3Int d = Around[a];
                var axes = new List<Vector3Int>();
                if (d.x != 0) axes.Add(new Vector3Int(d.x, 0, 0));
                if (d.y != 0) axes.Add(new Vector3Int(0, d.y, 0));
                if (d.z != 0) axes.Add(new Vector3Int(0, 0, d.z));
                var orders = new List<Vector3Int[]>();
                foreach (List<Vector3Int> order in Permutations(axes))
                {
                    var between = new List<Vector3Int>();
                    Vector3Int at = Vector3Int.zero;
                    for (int s = 0; s < order.Count - 1; s++)
                    {
                        at += order[s];
                        between.Add(at);
                    }
                    orders.Add(between.ToArray());
                }
                paths[a] = orders.ToArray();
            }
            return paths;
        }

        private static IEnumerable<List<Vector3Int>> Permutations(List<Vector3Int> items)
        {
            if (items.Count <= 1)
            {
                yield return new List<Vector3Int>(items);
                yield break;
            }
            for (int i = 0; i < items.Count; i++)
            {
                var rest = new List<Vector3Int>(items);
                rest.RemoveAt(i);
                foreach (List<Vector3Int> p in Permutations(rest))
                {
                    p.Insert(0, items[i]);
                    yield return p;
                }
            }
        }

        private static bool CanStep(Vector3Int from, int step, Vector3Int n, bool[] solid)
        {
            foreach (Vector3Int[] order in Paths[step])
            {
                bool clear = true;
                foreach (Vector3Int d in order)
                {
                    Vector3Int c = from + d;
                    if (Inside(c, n) && solid[Index(c.x, c.y, c.z, n)]) { clear = false; break; }
                }
                if (clear) return true;
            }
            return false;
        }

        /// <summary>
        /// Room at a surface: walk straight out from it (away from the solid cells around it) and keep the most open
        /// space met. A vent's floor gets its height; open ground gets the cap.
        /// </summary>
        private static byte ClearanceAt(Vector3Int c, Vector3Int n, bool[] solid, byte[] distance)
        {
            Vector3 outward = Vector3.zero;
            foreach (Vector3Int d in Around)
            {
                Vector3Int o = c + d;
                if (Inside(o, n) && solid[Index(o.x, o.y, o.z, n)]) outward -= ((Vector3)d).normalized;
            }
            if (outward.sqrMagnitude < 1e-4f) return 1;
            outward.Normalize();

            byte best = 1;
            Vector3 at = c;
            for (int s = 0; s < MaxClearance; s++)
            {
                at += outward;
                Vector3Int o = Vector3Int.RoundToInt(at);
                if (!Inside(o, n)) return MaxClearance;   // open to the edge of the box
                int i = Index(o.x, o.y, o.z, n);
                if (solid[i]) break;
                if (distance[i] > best) best = distance[i];
                if (best >= MaxClearance) break;
            }
            return best;
        }

        private static bool Inside(Vector3Int c, Vector3Int n) =>
            c.x >= 0 && c.y >= 0 && c.z >= 0 && c.x < n.x && c.y < n.y && c.z < n.z;

        private static int Index(int x, int y, int z, Vector3Int n) => x + n.x * (z + n.z * y);

        private static Vector3Int Cell(int i, Vector3Int n)
        {
            int x = i % n.x;
            int rest = i / n.x;
            return new Vector3Int(x, rest / n.z, rest % n.z);
        }
    }
}
