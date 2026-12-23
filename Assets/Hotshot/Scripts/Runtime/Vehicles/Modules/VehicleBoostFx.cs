using System;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Present only, every machine: boost flames. Each burst (VehicleNetState.Bursts went up) starts the Flame
    /// effect at every Exhaust Point and keeps it going for Flame Time, then lets it die out (emission stops; live
    /// particles finish). An optional Flash Light flares with it and fades over the same time.
    ///
    /// The flame is any particle system prefab (child systems included); one copy is made under each exhaust
    /// point at its origin, facing the point's forward (blue arrow), so point that out the back. Looped effects
    /// burn for the whole Flame Time; one-shot effects play once per burst.
    /// </summary>
    public sealed class VehicleBoostFx : VehicleModule
    {
        [Tooltip("Where the flames come out. Each one's forward (blue arrow) should point out the back.")]
        [SerializeField] private Transform[] exhaustPoints = Array.Empty<Transform>();
        [Tooltip("The flame: a particle system prefab (child systems are fine). One copy is made at each exhaust point.")]
        [SerializeField] private ParticleSystem flame;
        [Tooltip("How long the flames keep coming after each burst (s).")]
        [Unit("s")][SerializeField, Min(0.05f)] private float flameTime = 0.7f;

        [Header("Flash (optional)")]
        [Tooltip("A light that flares with the flames, e.g. an orange point light at the exhaust. Off between bursts.")]
        [SerializeField] private Light flashLight;
        [Tooltip("The flash light's intensity at the start of a burst; it fades out over Flame Time.")]
        [SerializeField, Min(0f)] private float flashIntensity = 8f;

        public override int Order => VehicleModuleOrder.Effects;

        private ParticleSystem[] _flames = Array.Empty<ParticleSystem>();
        private byte _lastBursts;
        private bool _hasLast;
        private float _flameLeft;   // s of flames still to come

        private bool _warnedGone;   // only warn once if a flame prefab destroys itself

        protected override void OnBind()
        {
            if (flashLight != null) flashLight.enabled = false;

            if (flame == null || exhaustPoints.Length == 0)
            {
                Debug.LogError($"[VehicleBoostFx] '{name}': " +
                               (flame == null ? "no Flame assigned" : "no Exhaust Points") + ", so boosts show no flames.", this);
                return;
            }

            _flames = new ParticleSystem[exhaustPoints.Length];
            for (int i = 0; i < exhaustPoints.Length; i++)
            {
                Transform point = exhaustPoints[i];
                if (point == null)
                {
                    Debug.LogError($"[VehicleBoostFx] '{name}': Exhaust Point {i} is empty.", this);
                    continue;
                }
                ParticleSystem copy = Instantiate(flame, point, false);
                copy.transform.localPosition = Vector3.zero;
                copy.transform.localRotation = Quaternion.identity;
                copy.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);   // in case it plays on awake
                _flames[i] = copy;
            }
        }

        public override void Present(in VehicleNetState state, float dt)
        {
            // The first state seen (spawning, joining late) is where we start: no flames for bursts before it.
            if (!_hasLast)
            {
                _lastBursts = state.Bursts;
                _hasLast = true;
            }
            if (state.Bursts != _lastBursts)
            {
                _lastBursts = state.Bursts;
                Ignite();
            }

            if (_flameLeft > 0f)
            {
                _flameLeft -= dt;
                if (_flameLeft <= 0f) Extinguish();
            }

            if (flashLight != null)
            {
                float flash = Mathf.Clamp01(_flameLeft / flameTime);
                flashLight.enabled = flash > 0f;
                flashLight.intensity = flashIntensity * flash * flash;   // bright punch, quick fade
            }
        }

        private void Ignite()
        {
            _flameLeft = flameTime;
            for (int i = 0; i < _flames.Length; i++)
            {
                if (_flames[i] != null)
                {
                    // From the top, so a burst chained onto a flame still burning kicks again (Play alone does nothing to one
                    // that's playing). What's already in the air stays.
                    _flames[i].Stop(true, ParticleSystemStopBehavior.StopEmitting);
                    _flames[i].Play(true);
                    continue;
                }
                if (exhaustPoints[i] != null && !_warnedGone)
                {
                    _warnedGone = true;
                    Debug.LogError($"[VehicleBoostFx] '{name}': the flame at '{exhaustPoints[i].name}' was destroyed. " +
                                   "The Flame prefab probably destroys itself when it finishes (e.g. a CFX_AutoDestruct script); " +
                                   "remove that from the prefab.", this);
                }
            }
        }

        private void Extinguish()
        {
            _flameLeft = 0f;
            foreach (ParticleSystem f in _flames)
                if (f != null) f.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }
    }
}
