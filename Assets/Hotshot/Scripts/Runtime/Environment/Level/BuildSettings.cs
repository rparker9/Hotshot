using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Level
{
    /// <summary>
    /// How LevelBuilder turns a plan into the 3D level, whatever its region: resolutions, the
    /// roads' size, the terrain and road materials, and how ground cover (trees, foliage, rocks)
    /// is spread and drawn. What each region looks like is in its RegionProfile and the zones'
    /// GroundCover assets.
    /// </summary>
    [CreateAssetMenu(fileName = "BuildSettings", menuName = "Level/Build Settings")]
    public sealed class BuildSettings : ScriptableObject
    {
        static readonly int[] HeightmapResolutions = { 513, 1025, 2049, 4097 };
        static readonly int[] AlphamapResolutions = { 256, 512, 1024, 2048 };

        [Header("Terrain")]
        [Tooltip("Heightmap samples per side: 513, 1025, 2049 or 4097. 2049 is about 4 m between samples on an 8 km level.")]
        public int heightmapResolution = 2049;
        [Tooltip("Ground-paint texels per side, where the zones' layers are painted: 256, 512, 1024 or 2048. 512 is about 16 m per texel on an 8 km level; zones blend over a cell (50 m) anyway.")]
        public int alphamapResolution = 512;

        [Header("Roads")]
        [Unit("m"), Tooltip("Width of the road surface.")]
        public float roadWidth = 6f;
        [Unit("m"), Tooltip("Beside the road, the width over which the carved ground eases back to the land. Wider = gentler cuttings and embankments.")]
        public float roadShoulder = 12f;

        [Header("Ground cover: keeping clear")]
        [Unit("m"), Tooltip("Trees keep this far from a road's edge (and from places).")]
        public float treeRoadClearance = 3f;
        [Unit("m"), Tooltip("Rocks keep this far from a road's edge (and from places).")]
        public float rockRoadClearance = 2f;
        [Unit("m"), Tooltip("Foliage keeps this far from a road's edge.")]
        public float foliageRoadClearance = 0.5f;
        [Unit("m"), Tooltip("Room kept clear round each place, on top of its marker's size.")]
        public float placeClearance = 12f;
        [Range(0f, 2f), Tooltip("No trees on ground steeper than this (rise over run).")]
        public float treeMaxSlope = 0.6f;
        [Unit("m"), Tooltip("No two trees closer than this, even where zones overlap.")]
        public float treeGap = 2.5f;

        [Header("Ground cover: how many trees")]
        [Unit("m"), Tooltip("Trees are at full density within this distance of a road...")]
        public float treeThinFrom = 250f;
        [Unit("m"), Tooltip("...thinning until this far away...")]
        public float treeThinTo = 700f;
        [Range(0f, 1f), Tooltip("...to this share of full density. 1 = no thinning. Most trees are far from roads, so this is the big saving.")]
        public float treeFarDensity = 0.4f;
        [Min(0), Tooltip("Hard cap. If more qualify, a random selection is kept, thinning the whole level evenly.")]
        public int maxTrees = 100000;
        [Min(0), Tooltip("Hard cap on rocks, the same way.")]
        public int maxRocks = 4000;

        [Header("Ground cover: foliage")]
        [Tooltip("Foliage cells per side (power of two). 2048 is about 4 m per cell on an 8 km level.")]
        public int detailResolution = 2048;
        [Unit("m"), Tooltip("Size of the patches foliage grows in.")]
        public float foliagePatchScale = 40f;

        [Header("Ground cover: drawing")]
        [Unit("m"), Tooltip("Trees are drawn out to this distance from the camera.")]
        public float treeDistance = 500f;
        [Unit("m"), Tooltip("Beyond this, trees are drawn as billboards. Ignored for trees with a LODGroup, and for plain mesh trees that have no billboard.")]
        public float treeBillboardDistance = 150f;
        [Unit("m"), Tooltip("Foliage is drawn out to this distance (Unity caps it at 250).")]
        public float detailDistance = 120f;
        [Range(0f, 1f), Tooltip("Scales the density of all foliage. 1 = full; lower it for speed.")]
        public float detailDensity = 1f;

        [Header("Look (optional)")]
        [Tooltip("Terrain material, e.g. URP's Terrain/Lit. Empty = URP's default.")]
        public Material terrainMaterial;
        [Tooltip("Road surface material. Its texture runs one tile per road width along the road. Empty = plain dirt colour.")]
        public Material roadMaterial;

        /// <summary>Snaps the resolutions to what Unity accepts.</summary>
        void OnValidate()
        {
            heightmapResolution = Closest(HeightmapResolutions, heightmapResolution);
            alphamapResolution = Closest(AlphamapResolutions, alphamapResolution);
            roadWidth = Mathf.Max(1f, roadWidth);
            roadShoulder = Mathf.Max(0f, roadShoulder);
            detailResolution = Mathf.ClosestPowerOfTwo(Mathf.Clamp(detailResolution, 64, 4096));
            treeThinTo = Mathf.Max(treeThinFrom, treeThinTo);
            treeGap = Mathf.Max(0f, treeGap);
            foliagePatchScale = Mathf.Max(1f, foliagePatchScale);
            detailDistance = Mathf.Clamp(detailDistance, 0f, 250f);
        }

        static int Closest(int[] options, int value)
        {
            int best = options[0];
            foreach (int option in options)
                if (Mathf.Abs(option - value) < Mathf.Abs(best - value)) best = option;
            return best;
        }
    }
}
