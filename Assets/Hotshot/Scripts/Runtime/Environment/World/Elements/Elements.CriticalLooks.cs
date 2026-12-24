using System.Collections.Generic;
using UnityEngine;
using Hotshot.Audio;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// How going critical looks and sounds, on every machine: a glowing shell over everything it's made of (Hotshot/Superheat,
    /// on the same copies as ice's frost), dull red to white and shaking, lighting what's around, with a roar that builds up.
    /// Then the explosion.
    /// </summary>
    public sealed partial class Elements
    {
        private const float GlowSpeed = 1.6f;      // of the way a second, at most: evens out the steps it's synced in
        private const float GlowLight = 8f;        // brightest
        private const float GlowLightReach = 5f;   // m
        private const float RoarLow = 0.9f, RoarHigh = 1.12f;          // pitch, cold to critical: barely, or it sounds like a ray gun
        private const float RoarMuffled = 500f, RoarOpen = 14000f;     // Hz: what gets through, so it grows harsher, not higher
        private const float RoarFlutter = 0.35f, FlutterSpeed = 14f;   // share of its volume it falters by, white-hot
        private const float BlastFxRadius = 3.5f;  // m: the blast the Critical Blast prefab is drawn for
        private const float BlastLife = 5f;        // s
        private static readonly Color DullRed = new(1f, 0.12f, 0.02f), WhiteHot = new(1f, 0.85f, 0.6f);

        private readonly List<Shell> _hotShells = new();
        private Light _hotLight;
        private AudioSource _roar;
        private AudioLowPassFilter _muffle;
        private float _hot, _roarVolume;   // hot: 0 to 1, eased

        private void ShowSuperheat()
        {
            if (_hot <= 0f)
            {
                DropShells(_hotShells);
                AddShells(transform, settings.superheat, "Superheat", _hotShells);
                StartRoar();
            }
            _hot = _blown ? 0f : Mathf.MoveTowards(_hot, Glow, GlowSpeed * Time.deltaTime);
            if (_hot <= 0f)
            {
                DropShells(_hotShells);
                if (_hotLight != null) _hotLight.enabled = false;
                if (_roar != null) _roar.Stop();
                return;
            }
            ShowShells(_hotShells, _hot);

            if (_hotLight == null)
            {
                _hotLight = new GameObject("Superheat Light").AddComponent<Light>();
                _hotLight.transform.SetParent(transform, false);
                _hotLight.type = LightType.Point;
                _hotLight.range = GlowLightReach;
                _hotLight.shadows = LightShadows.None;
            }
            _hotLight.enabled = true;
            _hotLight.transform.position = Center;
            _hotLight.color = Color.Lerp(DullRed, WhiteHot, _hot);
            _hotLight.intensity = GlowLight * _hot * _hot;

            if (_roar == null || _roarVolume <= 0f) return;
            _roar.transform.position = Center;
            float falter = Mathf.PerlinNoise(Time.time * FlutterSpeed, 0.5f) * RoarFlutter * _hot * _hot;   // unsteady near the end
            _roar.volume = _roarVolume * _hot * (1f - falter);
            _muffle.cutoffFrequency = RoarMuffled * Mathf.Pow(RoarOpen / RoarMuffled, _hot);
            _roar.pitch = Mathf.Lerp(RoarLow, RoarHigh, _hot);
        }

        private void StartRoar()
        {
            if (settings.roar == null) return;   // OnValidate says so
            if (_roar == null)
            {
                _roar = new GameObject("Superheat Roar").AddComponent<AudioSource>();
                _roar.transform.SetParent(transform, false);
                _roar.playOnAwake = false;
                _roar.dopplerLevel = 0f;
                _muffle = _roar.gameObject.AddComponent<AudioLowPassFilter>();
            }
            _roarVolume = settings.roar.SetUpLoop(_roar, spatial: true) ? _roar.volume : 0f;   // SoundDef logged why
            _roar.volume = 0f;
            if (_roarVolume > 0f) _roar.Play();
        }

        private void ShowCriticalBlast(Vector3 at, float radius)
        {
            if (settings.criticalBlast != null)
            {
                GameObject shown = FxPool.Play(settings.criticalBlast, at, Quaternion.identity, life: BlastLife);
                shown.transform.localScale *= radius / BlastFxRadius;   // its systems scale with it (Scaling Mode: Hierarchy)
            }
            if (settings.criticalSound != null) AudioService.PlayAt(settings.criticalSound, at);
        }
    }
}
