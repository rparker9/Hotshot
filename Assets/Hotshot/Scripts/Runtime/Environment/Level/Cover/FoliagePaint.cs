using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Hotshot.Level
{
    /// <summary>
    /// Scatters each zone's foliage as terrain details (instanced meshes). Each distinct model is
    /// one detail layer, however many covers list it, and at each point it covers
    ///
    ///     the sum over zones of:  how much of that zone is there  ×  that cover's amount  ×  patches
    ///
    /// so a grass used by two zones carries on across their border, thinning where one uses less of
    /// it. Patches come from noise per model (foliagePatchScale), scaled by each cover's patchiness.
    /// Nothing grows on roads, under water, or under placed rocks.
    ///
    /// Rows don't depend on each other, so they're worked on in parallel; the survey and the noise
    /// are read-only by then. Only the final SetDetailLayer touches Unity.
    /// </summary>
    public static class FoliagePaint
    {
        const int DetailCellsPerBatch = 32;     // detail cells Unity draws as one batch
        const float PatchEdgeLow = 0.35f;       // patch noise below this: none...
        const float PatchEdgeHigh = 0.65f;      // ...above this: full cover
        const int SeedSalt = 0x6c0e;

        /// <summary>One detail layer: a model, its look, and how much of it each zone grows.</summary>
        sealed class Layer
        {
            public CoverFoliage Look;           // from the first cover listing the model
            public float[] Amount;              // per zone
            public float[] Patchiness;          // per zone
        }

        public static void Apply(TerrainData data, CoverSurvey survey, RegionProfile region, BuildSettings build, Footprints rocks, int seed)
        {
            int zoneCount = Mathf.Max(1, region.zones.Count);
            var layers = Layers(region, zoneCount);
            if (layers.Count == 0) return;

            int resolution = build.detailResolution;
            data.SetDetailResolution(resolution, DetailCellsPerBatch);
            data.SetDetailScatterMode(DetailScatterMode.CoverageMode);
            data.detailPrototypes = Prototypes(layers);

            var bare = BareGround(survey, build, rocks, resolution);
            var cover = new int[resolution, resolution];
            var rng = new System.Random(seed ^ SeedSalt);
            float patchScale = 1f / build.foliagePatchScale;

            for (int k = 0; k < layers.Count; k++)
            {
                var layer = layers[k];
                var noise = new Noise2D(rng);   // its own patches

                Parallel.For(0, resolution, row =>
                {
                    var weights = new float[zoneCount];
                    for (int column = 0; column < resolution; column++)
                    {
                        cover[row, column] = 0;
                        if (bare[row, column]) continue;

                        var world = CellCentre(survey, resolution, column, row);
                        survey.ZoneWeights(world, weights);
                        float n = 0.5f + 0.5f * noise.Value(world.x * patchScale, world.y * patchScale);
                        float t = Mathf.Clamp01((n - PatchEdgeLow) / (PatchEdgeHigh - PatchEdgeLow));
                        float patch = t * t * (3f - 2f * t);

                        float amount = 0f;
                        for (int zone = 0; zone < zoneCount; zone++)
                            if (weights[zone] > 0f && layer.Amount[zone] > 0f)
                                amount += weights[zone] * layer.Amount[zone] * Mathf.Lerp(1f, patch, layer.Patchiness[zone]);

                        cover[row, column] = Mathf.RoundToInt(Mathf.Clamp01(amount) * 255f);
                    }
                });
                data.SetDetailLayer(0, 0, k, cover);
            }
        }

        // ---------- layers ----------

        /// <summary>Gathers every zone's foliage into one layer per distinct model.</summary>
        static List<Layer> Layers(RegionProfile region, int zoneCount)
        {
            var layers = new List<Layer>();
            var byModel = new Dictionary<GameObject, Layer>();
            for (int zone = 0; zone < region.zones.Count; zone++)
            {
                var groundCover = region.zones[zone].cover;
                if (groundCover == null) continue;
                foreach (var foliage in groundCover.foliage)
                {
                    if (foliage == null || foliage.prototype == null) continue;
                    if (!byModel.TryGetValue(foliage.prototype, out var layer))
                    {
                        layer = new Layer { Look = foliage, Amount = new float[zoneCount], Patchiness = new float[zoneCount] };
                        byModel[foliage.prototype] = layer;
                        layers.Add(layer);
                    }
                    else if (!SameLook(layer.Look, foliage))
                    {
                        Debug.LogWarning($"Foliage '{foliage.prototype.name}' has a different scale, density or tilt in '{groundCover.name}'. " +
                                         "A model is one detail layer, so the first cover's look is used everywhere.", groundCover);
                    }
                    layer.Amount[zone] += foliage.amount;
                    layer.Patchiness[zone] = groundCover.patchiness;
                }
            }
            return layers;
        }

        static bool SameLook(CoverFoliage a, CoverFoliage b) =>
            a.scale == b.scale && Mathf.Approximately(a.density, b.density) && Mathf.Approximately(a.alignToGround, b.alignToGround);

        static DetailPrototype[] Prototypes(List<Layer> layers)
        {
            var prototypes = new DetailPrototype[layers.Count];
            for (int k = 0; k < layers.Count; k++)
            {
                var look = layers[k].Look;
                prototypes[k] = new DetailPrototype
                {
                    prototype = look.prototype,
                    usePrototypeMesh = true,
                    useInstancing = true,
                    renderMode = DetailRenderMode.VertexLit,
                    minWidth = look.scale.x,
                    maxWidth = look.scale.y,
                    minHeight = look.scale.x,
                    maxHeight = look.scale.y,
                    density = look.density,
                    alignToGround = look.alignToGround,
                    healthyColor = Color.white,
                    dryColor = Color.white,
                };
            }
            return prototypes;
        }

        // ---------- where nothing grows ----------

        /// <summary>Detail cells where nothing may grow: roads, water, and under rocks.</summary>
        static bool[,] BareGround(CoverSurvey survey, BuildSettings build, Footprints rocks, int resolution)
        {
            var bare = new bool[resolution, resolution];
            Parallel.For(0, resolution, row =>
            {
                for (int column = 0; column < resolution; column++)
                {
                    var world = CellCentre(survey, resolution, column, row);
                    bare[row, column] = survey.AboveWater(world) < 0f || survey.NearRoad(world, build.foliageRoadClearance);
                }
            });

            // Rocks: every cell whose centre is inside a rock's footprint.
            float cellX = survey.SizeX / resolution, cellZ = survey.SizeZ / resolution;
            foreach (var (centre, radius) in rocks.Circles)
            {
                int c0 = Mathf.Max(0, Mathf.FloorToInt((centre.x - radius) / cellX));
                int c1 = Mathf.Min(resolution - 1, Mathf.FloorToInt((centre.x + radius) / cellX));
                int r0 = Mathf.Max(0, Mathf.FloorToInt((centre.y - radius) / cellZ));
                int r1 = Mathf.Min(resolution - 1, Mathf.FloorToInt((centre.y + radius) / cellZ));
                for (int row = r0; row <= r1; row++)
                for (int column = c0; column <= c1; column++)
                    if ((CellCentre(survey, resolution, column, row) - centre).sqrMagnitude < radius * radius)
                        bare[row, column] = true;
            }
            return bare;
        }

        /// <summary>World (x, z) at the centre of a detail cell.</summary>
        static Vector2 CellCentre(CoverSurvey survey, int resolution, int column, int row) =>
            new((column + 0.5f) / resolution * survey.SizeX, (row + 0.5f) / resolution * survey.SizeZ);
    }
}
