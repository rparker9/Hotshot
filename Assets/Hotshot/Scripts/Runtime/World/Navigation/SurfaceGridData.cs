using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// A baked surface grid (made by SurfaceGrid's Bake button; don't edit by hand). Space is split into cubic cells;
    /// a NODE is an empty cell touching something solid (floor, wall, ceiling, the inside of a vent). Links say where
    /// a creature on one node can get to next. Everything is in the SurfaceGrid's own space (cells from its corner),
    /// so it moves with the place.
    ///
    /// Storage is flat arrays (compact, fast to load): node i is at cell Nodes[i]; its links are LinkTo[LinkStart[i]
    /// .. LinkStart[i + 1]), each with a kind and a gate (0 = none; doors later).
    /// </summary>
    public sealed class SurfaceGridData : ScriptableObject
    {
        public enum LinkKind : byte
        {
            /// <summary>To a neighbouring node: across a floor, up a wall, round an edge, onto a ceiling.</summary>
            Crawl = 0,
            /// <summary>Straight down off a ledge or ceiling to the next surface below. One way.</summary>
            Drop = 1,
            /// <summary>Across a gap, within a tentacle's reach (not baked yet).</summary>
            Reach = 2,
        }

        [Tooltip("Edge of a cell (m).")]
        public float CellSize = 1f;
        [Tooltip("How many cells along each axis.")]
        public Vector3Int Cells;

        /// <summary>Each node's cell, packed (PackCell).</summary>
        public int[] Nodes = new int[0];
        /// <summary>Each node's room: how far (cells) open space runs straight out from its surface, capped.</summary>
        public byte[] Clearance = new byte[0];
        /// <summary>Node i's links are LinkTo[LinkStart[i] .. LinkStart[i + 1]). One longer than Nodes.</summary>
        public int[] LinkStart = new int[1];
        public int[] LinkTo = new int[0];
        public byte[] LinkKinds = new byte[0];
        /// <summary>Which gate (door) a link passes through, 0 = none. Nothing sets these yet.</summary>
        public byte[] LinkGates = new byte[0];

        [Tooltip("When it was baked, and how big it came out.")]
        public string BakeInfo = "";

        public int NodeCount => Nodes.Length;
        public int LinkCount => LinkTo.Length;

        private Dictionary<int, int> _lookup;

        // ============================================================
        // CELLS
        // ============================================================

        /// <summary>Most cells along any axis (10 bits each when packed).</summary>
        public const int MaxCellsPerAxis = 1024;

        public static int PackCell(Vector3Int c) => c.x | (c.y << 10) | (c.z << 20);
        public static Vector3Int UnpackCell(int packed) => new(packed & 1023, (packed >> 10) & 1023, (packed >> 20) & 1023);

        /// <summary>A node's cell.</summary>
        public Vector3Int CellOf(int node) => UnpackCell(Nodes[node]);

        /// <summary>The node in a cell, or -1.</summary>
        public int NodeAt(Vector3Int cell)
        {
            if (cell.x < 0 || cell.y < 0 || cell.z < 0 || cell.x >= Cells.x || cell.y >= Cells.y || cell.z >= Cells.z) return -1;
            if (_lookup == null || _lookup.Count != Nodes.Length) BuildLookup();
            return _lookup.TryGetValue(PackCell(cell), out int node) ? node : -1;
        }

        /// <summary>Forget the cell lookup (after a bake replaces the arrays).</summary>
        public void ClearLookup() => _lookup = null;

        private void BuildLookup()
        {
            _lookup = new Dictionary<int, int>(Nodes.Length);
            for (int i = 0; i < Nodes.Length; i++) _lookup[Nodes[i]] = i;
        }
    }
}
