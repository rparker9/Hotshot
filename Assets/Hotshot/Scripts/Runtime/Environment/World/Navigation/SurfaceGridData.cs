using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// A baked surface grid (made by SurfaceGrid's Bake button; don't edit by hand). Space is split into cubic cells;
    /// a NODE is an empty cell touching something solid (floor, wall, ceiling, the inside of a vent). Everything is in
    /// the SurfaceGrid's own space (cells from its corner), so it moves with the place.
    ///
    /// Where a creature on a node can get to next:
    ///  - Crawl: to a neighbouring node (one of the 26 cells around). Stored as one bit per neighbour (Steps), since a
    ///    crawl always goes to a neighbour; it never cuts a solid corner. Crawls go both ways.
    ///  - Drop: straight down off a ledge or ceiling to the next surface below. One way. Stored as pairs, sorted by
    ///    where they start (DropFrom, DropTo); there are few.
    /// Gates (per node, 0 = none) are for doors later: nothing sets them yet.
    /// </summary>
    public sealed class SurfaceGridData : ScriptableObject
    {
        [Tooltip("Edge of a cell (m).")]
        public float CellSize = 1f;
        [Tooltip("How many cells along each axis.")]
        public Vector3Int Cells;

        /// <summary>Each node's cell, packed (PackCell).</summary>
        public int[] Nodes = new int[0];
        /// <summary>Each node's room: how far (cells) open space runs straight out from its surface, capped.</summary>
        public byte[] Clearance = new byte[0];
        /// <summary>Each node's crawl steps: bit b set = it can crawl to the node at its cell + Around[b].</summary>
        public int[] Steps = new int[0];
        /// <summary>Which doorway a node is in, 0 = none. Nothing sets these yet.</summary>
        public byte[] Gates = new byte[0];
        /// <summary>Drops, as pairs: DropFrom[i] can drop to DropTo[i]. Sorted by DropFrom.</summary>
        public int[] DropFrom = new int[0];
        public int[] DropTo = new int[0];

        [Tooltip("When it was baked, and how big it came out.")]
        public string BakeInfo = "";

        public int NodeCount => Nodes.Length;

        /// <summary>Baked, and by this version (the arrays agree). False after a format change: bake again.</summary>
        public bool IsValid => Nodes.Length > 0 && Clearance.Length == Nodes.Length && Steps.Length == Nodes.Length
                               && Gates.Length == Nodes.Length && DropFrom.Length == DropTo.Length;

        // ============================================================
        // CELLS AND STEPS
        // ============================================================

        /// <summary>Most cells along any axis (10 bits each when packed).</summary>
        public const int MaxCellsPerAxis = 1024;

        /// <summary>The 26 cells around one, in the order Steps' bits use.</summary>
        public static readonly Vector3Int[] Around = BuildAround();

        /// <summary>How far each of the 26 steps is, in cells (1, √2 or √3).</summary>
        public static readonly float[] StepLength = BuildLengths();

        public static int PackCell(Vector3Int c) => c.x | (c.y << 10) | (c.z << 20);
        public static Vector3Int UnpackCell(int packed) => new(packed & 1023, (packed >> 10) & 1023, (packed >> 20) & 1023);

        /// <summary>A node's cell.</summary>
        public Vector3Int CellOf(int node) => UnpackCell(Nodes[node]);

        /// <summary>The node in a cell, or -1.</summary>
        public int NodeAt(Vector3Int cell)
        {
            if (cell.x < 0 || cell.y < 0 || cell.z < 0 || cell.x >= Cells.x || cell.y >= Cells.y || cell.z >= Cells.z) return -1;
            Prepare();
            return _lookup.TryGetValue(PackCell(cell), out int node) ? node : -1;
        }

        /// <summary>The node a crawl step leads to (bit 0..25), or -1 if it can't crawl that way.</summary>
        public int StepTo(int node, int bit)
        {
            if ((Steps[node] & (1 << bit)) == 0) return -1;
            return NodeAt(CellOf(node) + Around[bit]);
        }

        // ---- Drops (built once from the pairs, both ways) ----

        /// <summary>Where a node can drop to: DropTo[i] for i in [start, end).</summary>
        public void DropsFrom(int node, out int start, out int end)
        {
            Prepare();
            start = _dropOutStart[node];
            end = _dropOutStart[node + 1];
        }

        /// <summary>Which nodes drop onto this one: DropsInto(node) list, for searching backwards from a target.</summary>
        public List<int> DropsInto(int node)
        {
            Prepare();
            return _dropIn.TryGetValue(node, out List<int> list) ? list : NoDrops;
        }

        /// <summary>Forget what's worked out from the arrays (after a bake replaces them).</summary>
        public void ClearLookup() => _lookup = null;

        private static readonly List<int> NoDrops = new();
        private Dictionary<int, int> _lookup;
        private int[] _dropOutStart;
        private Dictionary<int, List<int>> _dropIn;

        private void Prepare()
        {
            if (_lookup != null && _lookup.Count == Nodes.Length) return;
            _lookup = new Dictionary<int, int>(Nodes.Length);
            for (int i = 0; i < Nodes.Length; i++) _lookup[Nodes[i]] = i;

            _dropOutStart = new int[Nodes.Length + 1];
            foreach (int from in DropFrom) _dropOutStart[from + 1]++;
            for (int i = 0; i < Nodes.Length; i++) _dropOutStart[i + 1] += _dropOutStart[i];

            _dropIn = new Dictionary<int, List<int>>();
            for (int i = 0; i < DropFrom.Length; i++)
            {
                if (!_dropIn.TryGetValue(DropTo[i], out List<int> list)) _dropIn[DropTo[i]] = list = new List<int>(2);
                list.Add(DropFrom[i]);
            }
        }

        private static Vector3Int[] BuildAround()
        {
            var list = new List<Vector3Int>(26);
            for (int y = -1; y <= 1; y++)
            for (int z = -1; z <= 1; z++)
            for (int x = -1; x <= 1; x++)
                if (x != 0 || y != 0 || z != 0) list.Add(new Vector3Int(x, y, z));
            return list.ToArray();
        }

        private static float[] BuildLengths()
        {
            var lengths = new float[Around.Length];
            for (int i = 0; i < Around.Length; i++) lengths[i] = ((Vector3)Around[i]).magnitude;
            return lengths;
        }
    }
}
