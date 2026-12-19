using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Scrapes: paint worn off where the body slides along the ground or a wall. Looks only, no damage.
    ///
    /// SERVER: each physics step of sliding wears the patch that's touching (Vehicle.Scraped). The wear is sent in steps of
    /// WearStep, so a long slide costs a few messages a patch, not one per physics step.
    /// EVERY MACHINE: hands the patches to the body shader, beside the holes (VehicleDamage.Holes.cs), in the same units:
    ///   _DamageScrapes[i]       = (middle xyz, radius), metres
    ///   _DamageScrapeLengths[i] = (middle to either end xyz, metres; amount 0..1)
    ///   _DamageScrapeNormals[i] = (into the body xyz, 0)
    ///   _DamageScrapeSlides[i]  = (which way it slid xyz, 0)
    ///   _DamageScrapeCount      = how many are in use
    /// </summary>
    public sealed partial class VehicleDamage
    {
        [Header("Scrapes")]
        [Tooltip("Slowest slide (m/s) that scratches the paint. Higher = only fast slides leave marks.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float scrapeStartSpeed = 1.5f;
        [Tooltip("Sliding this far (m) on the same spot takes the paint off completely. Higher = tougher paint.")]
        [Unit("m")][SerializeField, Min(0.1f)] private float scrapeDistance = 6f;
        [Tooltip("How far scratches reach around where it touches (m)")]
        [Unit("m")][SerializeField, Min(0.05f)] private float scrapeRadius = 0.35f;
        [Tooltip("Most scraped patches kept. Past this, sliding wears the nearest one. At most Scrape Slots (the shader's array size).")]
        [SerializeField, Range(1, ScrapeSlots)] private int maxScrapes = ScrapeSlots;

        /// <summary>Size of the shader's scrape arrays. Must match VEHICLE_SCRAPE_SLOTS in VehicleDamage.hlsl.</summary>
        public const int ScrapeSlots = 16;

        private const float WearStep = 0.1f;        // how much more worn before the others are told
        private const float SameSideDot = 0.7f;     // patches facing within about 45° of each other can be the same one

        private static readonly int ScrapesId = Shader.PropertyToID("_DamageScrapes");
        private static readonly int ScrapeLengthsId = Shader.PropertyToID("_DamageScrapeLengths");
        private static readonly int ScrapeNormalsId = Shader.PropertyToID("_DamageScrapeNormals");
        private static readonly int ScrapeSlidesId = Shader.PropertyToID("_DamageScrapeSlides");
        private static readonly int ScrapeCountId = Shader.PropertyToID("_DamageScrapeCount");

        private NetworkList<VehicleScrape> _scrapes;         // server-written
        private readonly List<float> _wear = new();          // server: each patch's real wear, ahead of what was sent

        // Always the full shader size: a property block array can't change length once set.
        private readonly Vector4[] _scrapeData = new Vector4[ScrapeSlots];
        private readonly Vector4[] _scrapeLengths = new Vector4[ScrapeSlots];
        private readonly Vector4[] _scrapeNormals = new Vector4[ScrapeSlots];
        private readonly Vector4[] _scrapeSlides = new Vector4[ScrapeSlots];
        private bool _scrapesDirty;

        /// <summary>Every scraped patch, in the root's local space. Read-only outside the server.</summary>
        public NetworkList<VehicleScrape> Scrapes => _scrapes;

        private void OnScrapesListChanged(NetworkListEvent<VehicleScrape> change) => _scrapesDirty = true;

        // ============================================================
        // SERVER
        // ============================================================

        private void ServerClearScrapes()
        {
            _scrapes.Clear();
            _wear.Clear();
        }

        private void OnScraped(VehicleScrapeContact contact)
        {
            if ((crashLayers & (1 << contact.Other.gameObject.layer)) == 0) return;
            float speed = contact.Slide.magnitude;
            if (speed < scrapeStartSpeed) return;

            SplitSize(contact.HalfSize, out Vector3 halfLength, out float halfWidth);
            var scrape = new VehicleScrape
            {
                Point = Unfold(transform.InverseTransformPoint(contact.Point)),
                HalfLength = halfLength,
                Normal = transform.InverseTransformDirection(contact.Normal),
                Slide = transform.InverseTransformDirection(contact.Slide / speed),
                Radius = scrapeRadius + halfWidth,
                Amount = WearStep,
            };

            // The patch it belongs to: same side, about the same place and size. With every slot used, the nearest.
            int near = -1, nearest = -1;
            float nearDistance = float.MaxValue, nearestDistance = float.MaxValue;
            for (int i = 0; i < _scrapes.Count; i++)
            {
                VehicleScrape other = _scrapes[i];
                float distance = Vector3.Distance(other.Point, scrape.Point);
                if (distance < nearestDistance) { nearest = i; nearestDistance = distance; }
                if (distance >= nearDistance || distance > other.Radius || Vector3.Dot(other.Normal, scrape.Normal) < SameSideDot
                    || Mathf.Abs(other.HalfLength.magnitude - halfLength.magnitude) > other.Radius) continue;
                near = i;
                nearDistance = distance;
            }

            if (near < 0 && _scrapes.Count < maxScrapes)
            {
                _scrapes.Add(scrape);
                _wear.Add(WearStep);
                return;
            }
            if (near < 0) near = nearest;

            _wear[near] = Mathf.Min(1f, _wear[near] + speed * Time.fixedDeltaTime / scrapeDistance);
            VehicleScrape worn = _scrapes[near];
            if (_wear[near] - worn.Amount < WearStep && (_wear[near] < 1f || worn.Amount >= 1f)) return;

            // Lean toward the new direction. Back and forth is the same scratch.
            Vector3 slide = Vector3.Dot(worn.Slide, scrape.Slide) < 0f ? -scrape.Slide : scrape.Slide;
            worn.Slide = Vector3.Slerp(worn.Slide, slide, 0.25f).normalized;
            worn.Amount = _wear[near];
            _scrapes[near] = worn;
        }

        // ============================================================
        // EVERY MACHINE
        // ============================================================

        /// <summary>Every frame: hand the scrapes to the shader, only when they changed.</summary>
        private void PresentScrapes()
        {
            if (!_scrapesDirty) return;
            _scrapesDirty = false;

            int count = Mathf.Min(_scrapes.Count, ScrapeSlots);
            foreach (Target target in _targets)
            {
                for (int i = 0; i < ScrapeSlots; i++)
                {
                    VehicleScrape scrape = i < count ? _scrapes[i] : default;
                    Vector3 p = target.RootToObject.MultiplyPoint3x4(Fold(scrape.Point)) * target.MetresPerUnit;
                    Vector3 l = target.RootToObject.MultiplyVector(scrape.HalfLength) * target.MetresPerUnit;
                    Vector3 n = target.RootToObject.MultiplyVector(scrape.Normal).normalized;
                    Vector3 s = target.RootToObject.MultiplyVector(scrape.Slide).normalized;
                    _scrapeData[i] = new Vector4(p.x, p.y, p.z, scrape.Radius);
                    _scrapeLengths[i] = new Vector4(l.x, l.y, l.z, scrape.Amount);
                    _scrapeNormals[i] = n;
                    _scrapeSlides[i] = s;
                }

                target.Renderer.GetPropertyBlock(_block);
                _block.SetVectorArray(ScrapesId, _scrapeData);
                _block.SetVectorArray(ScrapeLengthsId, _scrapeLengths);
                _block.SetVectorArray(ScrapeNormalsId, _scrapeNormals);
                _block.SetVectorArray(ScrapeSlidesId, _scrapeSlides);
                _block.SetFloat(ScrapeCountId, count);
                _block.SetFloat(MetresId, target.MetresPerUnit);
                target.Renderer.SetPropertyBlock(_block);
            }
        }
    }
}
