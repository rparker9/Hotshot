using UnityEngine;
using Hotshot.Audio;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>How a charge looks and sounds, on every machine: red to white, swelling, shaking at the end and hissing louder; then
    /// the explosion. Plain for now.</summary>
    public sealed partial class StickyCharge
    {
        private const float BurstLife = 5f;        // s
        private const float ShowsFrom = 0.5f;      // s before its time: gone sooner than that, it didn't explode (the game shut down)
        private const float Shakes = 38f;          // radians a second
        private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
        private static readonly Color Red = new(3f, 0.12f, 0.02f), White = new(9f, 6.5f, 3.5f);   // linear, HDR

        [Header("Looks")]
        [Tooltip("The charge itself, a child: it swells. Its material needs Emission on: it glows red to white.")]
        [SerializeField] private Renderer body;
        [Tooltip("How much it swells by the end, besides what the pressure adds. 0.5 = half again as big.")]
        [SerializeField, Range(0f, 2f)] private float swell = 0.5f;
        [Tooltip("Its light, a child. Empty = none.")]
        [SerializeField] private Light glow;
        [Tooltip("How bright the light gets.")]
        [SerializeField, Min(0f)] private float brightest = 5f;
        [Tooltip("The explosion. Every system's Scaling Mode must be Hierarchy.")]
        [SerializeField] private GameObject burst;
        [Tooltip("The blast radius that effect is drawn for: it's scaled to the real one.")]
        [Unit("m")][SerializeField, Min(0.1f)] private float burstDrawnFor = 3.5f;
        [Tooltip("The bang. A fed charge's is louder.")]
        [SerializeField] private SoundDef burstSound;
        [Tooltip("Loops while it burns down, louder and louder. Use a clip that loops cleanly. Empty = silent.")]
        [SerializeField] private SoundDef hiss;

        private MaterialPropertyBlock _block;
        private AudioSource _hissing;
        private Vector3 _bodyScale;
        private float _hissVolume;

        private void BeginLooks()
        {
            if (body == null)
                Debug.LogError($"[StickyCharge] {name}: no Body, so the charge is invisible. Assign the child with its mesh on the prefab.", this);
            else _bodyScale = body.transform.localScale;
            _block ??= new MaterialPropertyBlock();
            if (hiss == null) return;   // OnValidate says so
            _hissing = gameObject.AddComponent<AudioSource>();
            _hissing.playOnAwake = false;
            _hissing.dopplerLevel = 0f;
            _hissVolume = hiss.SetUpLoop(_hissing, spatial: true) ? _hissing.volume : 0f;   // SoundDef logged why
            _hissing.volume = 0f;
            if (_hissVolume > 0f) _hissing.Play();
        }

        private void ShowLooks()
        {
            float done = Mathf.Clamp01(_age / fuse), hot = done * done;
            if (body != null)
            {
                float shake = 0.12f * hot * Mathf.Sin(_age * Shakes);
                body.transform.localScale = _bodyScale * ((1f + swell * done) * (0.7f + 0.3f * Pressure) + shake);
                _block.SetColor(EmissionId, Color.Lerp(Red, White, hot));
                body.SetPropertyBlock(_block);
            }
            if (glow != null)
            {
                glow.color = Color.Lerp(new Color(1f, 0.15f, 0.05f), new Color(1f, 0.8f, 0.55f), hot);
                glow.intensity = brightest * (0.2f + 0.8f * hot);
            }
            if (_hissing != null) _hissing.volume = _hissVolume * (0.15f + 0.85f * hot);
        }

        /// <summary>Gone: it exploded, where this machine has it.</summary>
        private void EndLooks()
        {
            if (Left > ShowsFrom || (NetworkManager != null && NetworkManager.ShutdownInProgress)) return;
            if (burst != null)
            {
                GameObject shown = FxPool.Play(burst, transform.position, Quaternion.identity, life: BurstLife);
                shown.transform.localScale *= Reach / burstDrawnFor;
            }
            if (burstSound != null) AudioService.PlayAt(burstSound, transform.position, Mathf.Lerp(0.6f, 1f, Pressure - 1f));
        }

        private void OnValidate()
        {
            if (body == null) Debug.LogWarning($"[StickyCharge] {name}: no Body, so it's invisible. Assign the child with its mesh.", this);
            if (burst == null) Debug.LogWarning($"[StickyCharge] {name}: no Burst, so nothing shows as it explodes. Assign FX_Critical.", this);
            if (burstSound == null) Debug.LogWarning($"[StickyCharge] {name}: no Burst Sound, so it explodes in silence. Assign a Sound.", this);
            if (hiss == null) Debug.LogWarning($"[StickyCharge] {name}: no Hiss, so it burns down in silence. Assign a looping Sound.", this);
        }
    }
}
