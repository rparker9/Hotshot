using System.Collections.Generic;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// A place's surface grid: where creatures that can cling to anything (claimants) can get to, and how. One per
    /// place, on an empty object whose box (Size, centred on it, turning with it) covers everywhere they should find
    /// their way. Bake it in the editor (the button in the Inspector) after the place's static geometry changes;
    /// the result is a SurfaceGridData asset. The grid is in this object's space, so it moves with the place.
    ///
    /// Debug: select it to see the nodes (coloured by room: red = tight, green = open) and links (grey = crawl,
    /// blue = drop) near the Scene camera.
    ///
    /// Creatures find the grid they're in with At(position). Not baked: an error when something asks for it.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SurfaceGrid : MonoBehaviour
    {
        [Header("Bake")]
        [Tooltip("The box to cover (m), centred on this object.")]
        [SerializeField] private Vector3 size = new(100f, 30f, 100f);
        [Tooltip("Edge of a cell (m). Smaller finds narrower gaps but costs 8× the memory per halving.")]
        [Unit("m")][SerializeField, Range(0.25f, 4f)] private float cellSize = 1f;
        [Tooltip("What counts as solid. Only static colliders (no Rigidbody) are baked: things that move aren't the place.")]
        [SerializeField] private LayerMask solidLayers = ~0;
        [Tooltip("Furthest a creature drops off a ledge or ceiling to the surface below (m).")]
        [Unit("m")][SerializeField, Min(1f)] private float maxDrop = 20f;
        [Tooltip("The baked grid. Bake creates one if empty.")]
        [SerializeField] private SurfaceGridData data;

        [Header("Debug view (selected, Scene view)")]
        [SerializeField] private bool drawNodes = true;
        [SerializeField] private bool drawLinks = true;
        [Tooltip("Only draw within this distance of the Scene camera, so big grids stay fast.")]
        [Unit("m")][SerializeField, Min(1f)] private float drawRadius = 25f;
        [Tooltip("Only draw nodes with at least this much room (cells). 1 = all.")]
        [SerializeField, Range(1, SurfaceGridBaker.MaxClearance)] private int drawMinClearance = 1;

        private static readonly List<SurfaceGrid> s_all = new();
        private bool _warnedUnbaked;

        /// <summary>The enabled, baked grid whose box holds this point, or null.</summary>
        public static SurfaceGrid At(Vector3 world)
        {
            foreach (SurfaceGrid grid in s_all)
            {
                if (!grid.Contains(world)) continue;
                if (grid.data != null && grid.data.IsValid) return grid;
                if (!grid._warnedUnbaked)
                {
                    Debug.LogError($"[SurfaceGrid] {grid.name}: not baked (or baked by an older version), so nothing " +
                                   "can find its way here. Press Bake in its Inspector.", grid);
                    grid._warnedUnbaked = true;
                }
            }
            return null;
        }

        private void OnEnable() => s_all.Add(this);
        private void OnDisable() => s_all.Remove(this);

        // Statics survive Play Mode when domain reload is off; start each session clean.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => s_all.Clear();

        /// <summary>This point (world) is inside the grid's box.</summary>
        public bool Contains(Vector3 world)
        {
            Vector3 local = transform.InverseTransformPoint(world);
            return Mathf.Abs(local.x) <= size.x * 0.5f && Mathf.Abs(local.y) <= size.y * 0.5f
                && Mathf.Abs(local.z) <= size.z * 0.5f;
        }

        public Vector3 Size => size;
        public float CellSize => cellSize;
        public LayerMask SolidLayers => solidLayers;
        public float MaxDrop => maxDrop;
        public SurfaceGridData Data { get => data; set => data = value; }

        /// <summary>A cell's centre in this object's space, for a grid with this cell size (baking).</summary>
        public Vector3 CellCentreLocal(Vector3Int cell, float cellEdge) =>
            ((Vector3)cell + Vector3.one * 0.5f) * cellEdge - size * 0.5f;

        /// <summary>Where a node is, in the world.</summary>
        public Vector3 NodePosition(int node) =>
            transform.TransformPoint(CellCentreLocal(data.CellOf(node), data.CellSize));

        /// <summary>The cell a world point falls in (may be outside the grid).</summary>
        public Vector3Int CellAt(Vector3 world)
        {
            Vector3 local = transform.InverseTransformPoint(world) + size * 0.5f;
            return Vector3Int.FloorToInt(local / data.CellSize);
        }

        /// <summary>The node nearest a world point, searching up to Radius cells around it; -1 if none.</summary>
        public int NearestNode(Vector3 world, int radius = 2)
        {
            if (data == null || !data.IsValid) return -1;
            Vector3Int centre = CellAt(world);
            int best = -1;
            float bestSq = float.MaxValue;
            for (int y = -radius; y <= radius; y++)
            for (int z = -radius; z <= radius; z++)
            for (int x = -radius; x <= radius; x++)
            {
                int node = data.NodeAt(centre + new Vector3Int(x, y, z));
                if (node < 0) continue;
                float sq = (NodePosition(node) - world).sqrMagnitude;
                if (sq >= bestSq) continue;
                bestSq = sq;
                best = node;
            }
            return best;
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.4f, 0.8f, 1f, 0.5f); // Color: cyan, semi-transparent
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(Vector3.zero, size);
            Gizmos.matrix = Matrix4x4.identity;

            if (data == null || !data.IsValid || (!drawNodes && !drawLinks)) return;
            Vector3 eye = transform.position;
#if UNITY_EDITOR
            var view = UnityEditor.SceneView.lastActiveSceneView;
            if (view != null && view.camera != null) eye = view.camera.transform.position;
#endif
            float radiusSq = drawRadius * drawRadius;
            float dot = data.CellSize * 0.05f;
            Color crawl = new(0.6f, 0.6f, 0.6f, 0.35f), drop = new(0.3f, 0.5f, 1f, 0.8f);

            for (int i = 0; i < data.NodeCount; i++)
            {
                if (data.Clearance[i] < drawMinClearance) continue;
                Vector3 p = NodePosition(i);
                if ((p - eye).sqrMagnitude > radiusSq) continue;

                if (drawNodes)
                {
                    float room = Mathf.InverseLerp(1f, 6f, data.Clearance[i]);
                    Gizmos.color = Color.Lerp(Color.red, Color.green, room);
                    Gizmos.DrawSphere(p, dot);
                }
                if (!drawLinks) continue;
                Gizmos.color = crawl;
                for (int bit = 0; bit < SurfaceGridData.Around.Length; bit++)
                {
                    int to = data.StepTo(i, bit);
                    if (to > i) Gizmos.DrawLine(p, NodePosition(to));   // crawls go both ways: draw each once
                }
                data.DropsFrom(i, out int start, out int end);
                Gizmos.color = drop;
                for (int d = start; d < end; d++) Gizmos.DrawLine(p, NodePosition(data.DropTo[d]));
            }
        }
    }
}
