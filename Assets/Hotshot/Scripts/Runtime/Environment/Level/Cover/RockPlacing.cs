using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.Level
{
    /// <summary>
    /// Lays the level's rocks as scene objects with colliders (the vehicle hits them):
    ///
    ///   Outcrops      the region's, on steep ground (by slope, whatever the zone)
    ///   Shore stones  the region's, from the shallows up the bank
    ///   Zone rocks    each zone's GroundCover rocks, as strongly as that zone is there
    ///
    /// In that order, so later rocks fit around earlier ones. Rocks only overlap a little (Nestle),
    /// enough for a cluster to sit together. Each is sunk into the ground a little and tilted with
    /// it, and given mesh colliders if its prefab has no collider. Nothing goes on or beside roads,
    /// on places, or under water (except shore stones in the shallows). Past maxRocks, a random
    /// selection is kept, thinning the whole level evenly.
    ///
    /// The kept rocks' footprints are handed back so trees and foliage can keep clear of them.
    /// </summary>
    public static class RockPlacing
    {
        const int SeedSalt = 0x40c5;
        const float Nestle = 0.75f;     // rocks may overlap by a quarter of their footprint, so clusters sit against each other

        /// <summary>One rock decided on, before it's made into a scene object.</summary>
        struct Placement
        {
            public GameObject Prefab;
            public Vector3 Position;
            public Quaternion Rotation;
            public float Scale;
            public Vector2 Ground;      // where it stands, for its footprint
            public float Radius;
        }

        /// <summary>A prefab's size, measured once: how far it reaches out from its pivot and how tall it is.</summary>
        struct Size
        {
            public float Radius;        // metres, on the ground, at scale 1
            public float Bottom;        // metres from the pivot down to the lowest point (negative if below)
            public float Height;
        }

        /// <returns>The placed rocks' footprints.</returns>
        public static Footprints Place(Transform parent, CoverSurvey survey, RegionProfile region, BuildSettings build, int seed)
        {
            var rng = new System.Random(seed ^ SeedSalt);
            var sizes = new Dictionary<GameObject, Size>();
            var placements = new List<Placement>();
            var taken = new Footprints();     // everything decided on, so later rocks fit around earlier ones
            var weights = new float[Mathf.Max(1, region.zones.Count)];

            void Scatter(RockScatter scatter, System.Func<Vector2, float> strength, bool shallows)
            {
                if (scatter == null || scatter.IsEmpty) return;
                ScatterOne(scatter, strength, shallows ? region.shoreDepth : 0f, survey, build, taken, sizes, placements, rng);
            }

            Scatter(region.outcrops, world => Ramp(region.outcropSlopeStart, region.outcropSlopeFull, survey.Slope(world)), false);

            if (survey.Plan.HasWater)
                Scatter(region.shoreStones, world =>
                {
                    float above = survey.AboveWater(world);
                    return above >= -region.shoreDepth && above <= region.shoreRise ? 1f : 0f;
                }, true);

            for (int z = 0; z < region.zones.Count; z++)
            {
                var cover = region.zones[z].cover;
                if (cover == null) continue;
                int zone = z;
                Scatter(cover.rocks, world =>
                {
                    survey.ZoneWeights(world, weights);
                    return weights[zone];
                }, false);
            }

            if (placements.Count > build.maxRocks) KeepRandom(placements, build.maxRocks, rng);

            var holder = new GameObject("Rocks").transform;
            holder.SetParent(parent, false);
            var kept = new Footprints();
            foreach (var placement in placements)
            {
                Make(placement, holder);
                kept.Add(placement.Ground, placement.Radius);
            }
            return kept;
        }

        // ---------- deciding where ----------

        static void ScatterOne(RockScatter scatter, System.Func<Vector2, float> strength, float maxDepth, CoverSurvey survey,
            BuildSettings build, Footprints taken, Dictionary<GameObject, Size> sizes, List<Placement> placements, System.Random rng)
        {
            float spacing = Mathf.Max(1f, scatter.spacing);
            int columns = Mathf.FloorToInt(survey.SizeX / spacing), rows = Mathf.FloorToInt(survey.SizeZ / spacing);

            for (int row = 0; row < rows; row++)
            for (int column = 0; column < columns; column++)
            {
                var centre = new Vector2((column + (float)rng.NextDouble()) * spacing, (row + (float)rng.NextDouble()) * spacing);
                if (rng.NextDouble() >= scatter.chance * Mathf.Clamp01(strength(centre))) continue;

                int count = rng.Next(Mathf.Max(1, scatter.clusterSize.x), Mathf.Max(1, scatter.clusterSize.y) + 1);
                float firstScale = 0f;
                for (int i = 0; i < count; i++)
                {
                    var piece = Pick(scatter.pieces, rng);
                    var size = SizeOf(piece.prefab, sizes);

                    float scale = Mathf.Lerp(piece.scale.x, piece.scale.y, (float)rng.NextDouble());
                    if (i == 0) firstScale = scale;
                    else scale = firstScale * scatter.followerScale * Mathf.Lerp(0.7f, 1.3f, (float)rng.NextDouble());

                    var world = i == 0 ? centre : centre + RandomInCircle(rng) * scatter.clusterRadius;
                    float radius = size.Radius * scale;
                    if (!Allowed(world, radius, maxDepth, survey, build) || taken.Overlaps(world, radius * Nestle)) continue;

                    taken.Add(world, radius);
                    placements.Add(Decide(piece.prefab, size, world, scale, radius, scatter, survey, rng));
                }
            }
        }

        /// <summary>Inside the level, clear of roads and places, and no deeper in water than <paramref name="maxDepth"/>.</summary>
        static bool Allowed(Vector2 world, float radius, float maxDepth, CoverSurvey survey, BuildSettings build)
        {
            if (!survey.InLevel(world)) return false;
            if (survey.AboveWater(world) < -maxDepth) return false;
            if (survey.NearRoad(world, radius + build.rockRoadClearance)) return false;
            return !survey.NearPlace(world, radius + build.placeClearance);
        }

        static Placement Decide(GameObject prefab, Size size, Vector2 world, float scale, float radius, RockScatter scatter,
            CoverSurvey survey, System.Random rng)
        {
            var up = Vector3.Slerp(Vector3.up, survey.Normal(world), scatter.alignToGround);
            var tilt = Quaternion.FromToRotation(Vector3.up, up);
            var yaw = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);

            // Lift the pivot so the lowest point meets the ground, then sink by a share of the height.
            float lift = -(size.Bottom + scatter.sink * size.Height) * scale;
            var position = new Vector3(world.x, survey.Height(world), world.y) + up * lift;

            return new Placement { Prefab = prefab, Position = position, Rotation = tilt * yaw, Scale = scale, Ground = world, Radius = radius };
        }

        // ---------- making the scene objects ----------

        static void Make(Placement placement, Transform holder)
        {
            var rock = Object.Instantiate(placement.Prefab, holder);
            rock.name = placement.Prefab.name;
            rock.transform.SetLocalPositionAndRotation(placement.Position, placement.Rotation);
            rock.transform.localScale = Vector3.one * placement.Scale;

            if (rock.GetComponentInChildren<Collider>() != null) return;
            foreach (var filter in rock.GetComponentsInChildren<MeshFilter>())
                if (filter.sharedMesh != null) filter.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
        }

        /// <summary>Measures a prefab once (by making a copy and reading its renderers' bounds), then remembers it.</summary>
        static Size SizeOf(GameObject prefab, Dictionary<GameObject, Size> sizes)
        {
            if (sizes.TryGetValue(prefab, out var known)) return known;

            var copy = Object.Instantiate(prefab);
            copy.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            copy.transform.localScale = Vector3.one;
            var renderers = copy.GetComponentsInChildren<Renderer>();

            var size = new Size { Radius = 0.5f, Bottom = 0f, Height = 1f };
            if (renderers.Length > 0)
            {
                var bounds = renderers[0].bounds;
                foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
                size.Radius = Mathf.Max(Mathf.Abs(bounds.center.x) + bounds.extents.x, Mathf.Abs(bounds.center.z) + bounds.extents.z);
                size.Bottom = bounds.min.y;
                size.Height = bounds.size.y;
            }
            else
            {
                Debug.LogWarning($"Rock prefab '{prefab.name}' has no renderers; treating it as a 1 m rock.", prefab);
            }

            if (Application.isPlaying) Object.Destroy(copy);
            else Object.DestroyImmediate(copy);
            sizes[prefab] = size;
            return size;
        }

        // ---------- helpers ----------

        /// <summary>0 below <paramref name="from"/>, 1 above <paramref name="to"/>, smooth between.</summary>
        static float Ramp(float from, float to, float x)
        {
            float t = Mathf.Clamp01((x - from) / Mathf.Max(1e-4f, to - from));
            return t * t * (3f - 2f * t);
        }

        /// <summary>A random piece, chosen by weight, from those with a prefab. IsEmpty guarantees there is one.</summary>
        static RockPiece Pick(RockPiece[] pieces, System.Random rng)
        {
            float total = 0f;
            foreach (var piece in pieces)
                if (piece != null && piece.prefab != null && piece.weight > 0f) total += piece.weight;

            float pick = (float)rng.NextDouble() * total;
            RockPiece last = null;
            foreach (var piece in pieces)
            {
                if (piece == null || piece.prefab == null || piece.weight <= 0f) continue;
                last = piece;
                pick -= piece.weight;
                if (pick <= 0f) return piece;
            }
            return last;    // only reached through rounding
        }

        static Vector2 RandomInCircle(System.Random rng)
        {
            float angle = (float)(rng.NextDouble() * Mathf.PI * 2.0);
            float distance = Mathf.Sqrt((float)rng.NextDouble());    // square root: spread evenly, not bunched in the middle
            return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
        }

        /// <summary>Keeps a random <paramref name="count"/> of the placements (a partial shuffle).</summary>
        static void KeepRandom(List<Placement> placements, int count, System.Random rng)
        {
            for (int i = 0; i < count; i++)
            {
                int j = rng.Next(i, placements.Count);
                (placements[i], placements[j]) = (placements[j], placements[i]);
            }
            placements.RemoveRange(count, placements.Count - count);
        }
    }
}
