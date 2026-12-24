using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.Level
{
    /// <summary>
    /// Plants trees with Unity's terrain tree system (instanced, culled by distance, collisions from
    /// each prefab's collider).
    ///
    /// Each zone whose GroundCover has trees plants its own: points on a jittered grid the cover's
    /// treeSpacing apart, each kept with a chance of
    ///
    ///     the cover's treeFill  ×  how much of that zone is there  ×  the thinning away from roads
    ///
    /// so where zones blend their trees mix, and forests are thick along the roads the players see
    /// and thinner deep in the woods they don't (most of the trees, so it's the big saving).
    ///
    /// Every tree keeps clear of roads, places, water, steep ground, rocks, and other trees
    /// (treeGap). Past maxTrees, a random selection is kept, thinning the whole level evenly.
    /// </summary>
    public static class TreePlanting
    {
        const float AboveWater = 0.5f;      // metres: trees need at least this much dry ground
        const int SeedSalt = 0x7ae5;

        /// <returns>How many trees were planted.</returns>
        public static int Plant(TerrainData data, CoverSurvey survey, RegionProfile region, BuildSettings build, Footprints rocks, int seed)
        {
            var prototypeIndex = Prototypes(region, out var prototypes);
            data.treePrototypes = prototypes;
            if (prototypes.Length == 0) return 0;

            var rng = new System.Random(seed ^ SeedSalt);
            var trees = new List<TreeInstance>();
            var standing = new Footprints();
            var weights = new float[Mathf.Max(1, region.zones.Count)];
            float gap = 0.5f * build.treeGap;   // each tree's footprint radius: two never closer than treeGap

            for (int zone = 0; zone < region.zones.Count; zone++)
            {
                var cover = region.zones[zone].cover;
                if (cover == null || cover.trees.Length == 0) continue;

                int columns = Mathf.FloorToInt(survey.SizeX / cover.treeSpacing), rows = Mathf.FloorToInt(survey.SizeZ / cover.treeSpacing);
                for (int row = 0; row < rows; row++)
                for (int column = 0; column < columns; column++)
                {
                    var world = new Vector2((column + (float)rng.NextDouble()) * cover.treeSpacing, (row + (float)rng.NextDouble()) * cover.treeSpacing);

                    survey.ZoneWeights(world, weights);
                    float chance = cover.treeFill * weights[zone] * RoadThinning(survey.FromRoadRoughly(world), build);
                    if (rng.NextDouble() >= chance || !Allowed(world, survey, build)) continue;
                    if (rocks.Overlaps(world, gap) || standing.Overlaps(world, gap)) continue;

                    var tree = Pick(cover.trees, rng);
                    if (tree == null) continue;
                    standing.Add(world, gap);
                    trees.Add(Instance(tree, prototypeIndex[tree.prefab], world, survey, rng));
                }
            }

            if (trees.Count > build.maxTrees) KeepRandom(trees, build.maxTrees, rng);
            data.SetTreeInstances(trees.ToArray(), true);
            return trees.Count;
        }

        // ---------- where ----------

        /// <summary>1 near roads, falling to treeFarDensity once far from them.</summary>
        static float RoadThinning(float fromRoad, BuildSettings build)
        {
            float t = Mathf.Clamp01((fromRoad - build.treeThinFrom) / Mathf.Max(1f, build.treeThinTo - build.treeThinFrom));
            return Mathf.Lerp(1f, build.treeFarDensity, t * t * (3f - 2f * t));
        }

        static bool Allowed(Vector2 world, CoverSurvey survey, BuildSettings build)
        {
            if (survey.AboveWater(world) < AboveWater) return false;
            if (survey.Slope(world) > build.treeMaxSlope) return false;
            if (survey.NearRoad(world, build.treeRoadClearance)) return false;
            return !survey.NearPlace(world, build.placeClearance);
        }

        // ---------- which ----------

        /// <summary>
        /// One terrain tree prototype per distinct prefab across every zone's cover (a prefab in two
        /// covers is still one prototype). Returns each prefab's prototype index.
        /// </summary>
        static Dictionary<GameObject, int> Prototypes(RegionProfile region, out TreePrototype[] prototypes)
        {
            var index = new Dictionary<GameObject, int>();
            var list = new List<TreePrototype>();
            var noCollider = new List<string>();
            var childCollider = new List<string>();
            foreach (var zone in region.zones)
            {
                if (zone.cover == null) continue;
                foreach (var tree in zone.cover.trees)
                {
                    if (tree == null || tree.prefab == null || index.ContainsKey(tree.prefab)) continue;
                    // Terrain trees only collide with a collider on the prefab's ROOT; children are ignored.
                    if (tree.prefab.GetComponent<Collider>() == null)
                        (tree.prefab.GetComponentInChildren<Collider>() != null ? childCollider : noCollider).Add(tree.prefab.name);
                    index[tree.prefab] = list.Count;
                    list.Add(new TreePrototype { prefab = tree.prefab });
                }
            }
            if (noCollider.Count > 0)
                Debug.LogWarning($"{noCollider.Count} tree prefab(s) in '{region.name}' have no collider, so players and the vehicle " +
                                 $"pass through them: {string.Join(", ", noCollider)}.", region);
            if (childCollider.Count > 0)
                Debug.LogWarning($"{childCollider.Count} tree prefab(s) in '{region.name}' have their collider on a child object. Terrain " +
                                 $"trees only use a collider on the prefab's root, so these don't collide: {string.Join(", ", childCollider)}.", region);
            prototypes = list.ToArray();
            return index;
        }

        /// <summary>A random tree, chosen by weight, from those with a prefab; null if none.</summary>
        static CoverTree Pick(CoverTree[] trees, System.Random rng)
        {
            float total = 0f;
            foreach (var tree in trees)
                if (tree != null && tree.prefab != null && tree.weight > 0f) total += tree.weight;
            if (total <= 0f) return null;

            float pick = (float)rng.NextDouble() * total;
            CoverTree last = null;
            foreach (var tree in trees)
            {
                if (tree == null || tree.prefab == null || tree.weight <= 0f) continue;
                last = tree;
                pick -= tree.weight;
                if (pick <= 0f) return tree;
            }
            return last;    // only reached through rounding
        }

        static TreeInstance Instance(CoverTree tree, int prototype, Vector2 world, CoverSurvey survey, System.Random rng)
        {
            float scale = Mathf.Lerp(tree.scale.x, tree.scale.y, (float)rng.NextDouble());
            return new TreeInstance
            {
                position = new Vector3(world.x / survey.SizeX, 0f, world.y / survey.SizeZ),    // height snaps to the terrain
                widthScale = scale,
                heightScale = scale,
                rotation = (float)(rng.NextDouble() * Mathf.PI * 2.0),
                color = Color.white,
                lightmapColor = Color.white,
                prototypeIndex = prototype,
            };
        }

        /// <summary>Keeps a random <paramref name="count"/> of the trees (a partial shuffle).</summary>
        static void KeepRandom(List<TreeInstance> trees, int count, System.Random rng)
        {
            for (int i = 0; i < count; i++)
            {
                int j = rng.Next(i, trees.Count);
                (trees[i], trees[j]) = (trees[j], trees[i]);
            }
            trees.RemoveRange(count, trees.Count - count);
        }
    }
}
