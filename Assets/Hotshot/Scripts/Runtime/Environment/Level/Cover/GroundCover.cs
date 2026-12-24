using System;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Level
{
    /// <summary>
    /// What covers one kind of ground: its trees, its foliage and the rocks lying on it. A zone
    /// points at one (ZoneDefinition.cover); one asset can serve several zones and regions, so a
    /// grass or boulder list is set up once. Entries don't say where they go: the zone does.
    ///
    /// Where zones meet, each zone's cover is weighted by how much of that zone is there, the same
    /// blend as the ground paint, so a forest thins out into a field instead of stopping at a line.
    /// </summary>
    [CreateAssetMenu(fileName = "GroundCover", menuName = "Level/Ground Cover")]
    public sealed class GroundCover : ScriptableObject
    {
        [Header("Trees")]
        public CoverTree[] trees = new CoverTree[0];
        [Unit("m"), Tooltip("Trees are considered on a grid this far apart. Smaller = denser (and many more trees).")]
        public float treeSpacing = 10f;
        [Range(0f, 1f), Tooltip("Chance each grid spot gets a tree. Spacing 8 and fill 0.9 is thick forest; 70 and 0.35 is lone field trees.")]
        public float treeFill = 0.5f;

        [Header("Foliage (terrain details)")]
        public CoverFoliage[] foliage = new CoverFoliage[0];
        [Range(0f, 1f), Tooltip("0 = foliage is even all over this ground; 1 = it only grows in patches.")]
        public float patchiness = 0.6f;

        [Header("Rocks")]
        [Tooltip("Boulders, logs, stumps lying on this ground. Real objects with colliders: the vehicle hits them.")]
        public RockScatter rocks = new();

        void OnValidate() => treeSpacing = Mathf.Max(2f, treeSpacing);
    }

    /// <summary>One kind of tree.</summary>
    [Serializable]
    public sealed class CoverTree
    {
        [Tooltip("A tree prefab or model. Give it a collider (e.g. a capsule round the trunk) if things should hit it.")]
        public GameObject prefab;
        [Min(0f), Tooltip("How common this tree is among this cover's trees.")] public float weight = 1f;
        [Tooltip("Random size range, as a multiple of the prefab's own size.")] public Vector2 scale = new(0.8f, 1.2f);
    }

    /// <summary>
    /// One kind of small plant scattered as a terrain detail (instanced mesh): grass, ferns,
    /// mushrooms, wheat. The same model in several covers is drawn as one detail layer; its look
    /// (scale, density, tilt) comes from the first cover that lists it, its amount from each cover.
    /// </summary>
    [Serializable]
    public sealed class CoverFoliage
    {
        [Tooltip("A mesh model or prefab with a MeshFilter and MeshRenderer on its root.")]
        public GameObject prototype;
        [Range(0f, 1f), Tooltip("Share of this ground it covers, before patchiness.")] public float amount = 1f;
        [Tooltip("How tightly instances pack where it grows (Unity's coverage density).")] public float density = 1f;
        [Tooltip("Random size range, as a multiple of the mesh's own size.")] public Vector2 scale = new(0.8f, 1.2f);
        [Range(0f, 1f), Tooltip("0 = stand upright, 1 = tilt with the ground.")] public float alignToGround = 0.5f;
    }

    /// <summary>
    /// How one set of rocks is scattered. The level is split into squares <c>spacing</c> across;
    /// each square gets a cluster with <c>chance</c> (times how strongly its ground is there). A
    /// cluster is one large piece with smaller ones around it.
    /// </summary>
    [Serializable]
    public sealed class RockScatter
    {
        public RockPiece[] pieces = new RockPiece[0];
        [Unit("m"), Tooltip("One cluster considered per square this size. Smaller = more clusters.")]
        public float spacing = 40f;
        [Range(0f, 1f), Tooltip("Chance of a cluster in each square, where its ground is fully there.")]
        public float chance = 0.4f;
        [Tooltip("Pieces per cluster, picked at random in this range. The first is the biggest.")]
        public Vector2Int clusterSize = new(1, 3);
        [Unit("m"), Tooltip("The rest of a cluster lies within this distance of its first piece.")]
        public float clusterRadius = 5f;
        [Range(0.1f, 1f), Tooltip("The rest of a cluster are about this size compared to the first piece.")]
        public float followerScale = 0.5f;
        [Range(0f, 0.8f), Tooltip("Share of each piece's height sunk into the ground, so rocks look bedded in rather than set down.")]
        public float sink = 0.2f;
        [Range(0f, 1f), Tooltip("0 = stand upright, 1 = tilt with the ground.")]
        public float alignToGround = 0.7f;

        public bool IsEmpty
        {
            get
            {
                foreach (var piece in pieces)
                    if (piece != null && piece.prefab != null && piece.weight > 0f) return false;
                return true;
            }
        }
    }

    /// <summary>One kind of rock (or log, or stump) in a scatter.</summary>
    [Serializable]
    public sealed class RockPiece
    {
        [Tooltip("A model or prefab. If it has no collider, a mesh collider is added to each mesh when placed.")]
        public GameObject prefab;
        [Min(0f), Tooltip("How common this piece is in its scatter.")] public float weight = 1f;
        [Tooltip("Random size range, as a multiple of the prefab's own size.")] public Vector2 scale = new(0.8f, 1.4f);
    }
}
