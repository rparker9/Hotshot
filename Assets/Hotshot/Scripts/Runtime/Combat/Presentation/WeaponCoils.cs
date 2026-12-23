using System;
using UnityEngine;
using Hotshot.Audio;
using Hotshot.Core;
using Hotshot.World;
using Random = UnityEngine.Random;

namespace Hotshot.Combat
{
    /// <summary>
    /// The spinning works on a gun model (the Arc Chainer's): rings that whirl up while it fires and wind down after, a core
    /// that glows with them, small arcs leaping between them, a light at the muzzle, and the gun's Loop sound, rising with
    /// the spin. Every machine, looks and sound only: the gun fires at once, spun up or not. WeaponModel.OnFired drives it.
    /// </summary>
    public sealed class WeaponCoils : MonoBehaviour
    {
        [Serializable]
        public struct Ring
        {
            [Tooltip("Turns around its own Z.")]
            public Transform part;
            [Tooltip("At full spin. Minus = the other way. Ring lumps passing faster than half their spacing per frame look " +
                     "like they turn backward (at 60 fps: 1800 for 6 lumps, 1350 for 8, 2700 for 4).")]
            [Unit("°/s")] public float speed;
            [Tooltip("Where its arcs start: how far out from its middle.")]
            [Unit("m")][Min(0f)] public float radius;
        }

        private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        [Tooltip("From the back of the gun to the front. Arcs leap from each to the next.")]
        [SerializeField] private Ring[] rings = new Ring[0];
        [Tooltip("How long firing takes to bring the rings to full spin. Looks only: it fires at once.")]
        [Unit("s")][SerializeField, Min(0.01f)] private float spinUp = 0.45f;
        [Tooltip("How long they take to stop after it.")]
        [Unit("s")][SerializeField, Min(0.01f)] private float windDown = 1.8f;

        [Header("Glow")]
        [Tooltip("Parts that glow (materials with Emission on).")]
        [SerializeField] private Renderer[] glows = new Renderer[0];
        [Tooltip("At full spin.")]
        [SerializeField, ColorUsage(false, true)] private Color glow = new(0.5f, 2f, 6f);
        [Tooltip("Share of the glow left when it's still.")]
        [SerializeField, Range(0f, 1f)] private float idleGlow = 0.08f;
        [Tooltip("Flickers for as long as it fires. Empty = none.")]
        [SerializeField] private Light flicker;
        [Tooltip("The light's brightest.")]
        [SerializeField, Min(0f)] private float flickerIntensity = 4.5f;

        [Header("Arcs")]
        [Tooltip("The lightning (Prefabs/FX_Arc).")]
        [SerializeField] private ArcBolt bolt;
        [Tooltip("Small arcs a second between the rings, at full spin.")]
        [SerializeField, Min(0f)] private float arcsPerSecond = 22f;
        [Tooltip("How thick they are.")]
        [Unit("m")][SerializeField, Min(0.001f)] private float arcWidth = 0.014f;

        [Header("Sound (the weapon's Loop)")]
        [Tooltip("Its pitch as the rings start turning, and at full spin.")]
        [SerializeField] private Vector2 pitch = new(0.55f, 1f);

        private const float ArcLife = 0.07f;   // s

        private MaterialPropertyBlock _block;
        private AudioSource _hum;
        private SoundDef _humSound;
        private float _humVolume;
        private float _until, _spin, _arcDue;   // spin: 0 still to 1

        /// <summary>One shot, on every machine. It keeps firing until they stop coming.</summary>
        /// <param name="local">Your own gun: the hum is in your ears, not out in the world.</param>
        public void OnFired(WeaponDefinition def, bool local)
        {
            _until = Time.time + def.firing.Lasting;
            if (def.sound.loop == null || _humSound == def.sound.loop) return;   // none: WeaponDefinition's OnValidate says so
            _humSound = def.sound.loop;
            if (_hum == null)
            {
                _hum = gameObject.AddComponent<AudioSource>();
                _hum.playOnAwake = false;
                _hum.dopplerLevel = 0f;
            }
            if (!_humSound.SetUpLoop(_hum, spatial: !local))   // SoundDef logged why
            {
                Destroy(_hum);
                _hum = null;
                return;
            }
            _humVolume = _hum.volume;
            _hum.volume = 0f;
        }

        private void Awake()
        {
            if (rings.Length == 0 || bolt == null)
                Debug.LogWarning($"[WeaponCoils] {name}: no {(rings.Length == 0 ? "Rings, so nothing spins" : "Bolt (Prefabs/FX_Arc), so no arcs leap between its rings")}.", this);
            foreach (Ring ring in rings)
                if (ring.part == null) Debug.LogError($"[WeaponCoils] {name}: a ring has no Part. Assign it, or remove the ring.", this);
        }

        private void OnDisable()
        {
            // Put away: it comes back out still.
            _spin = 0f;
            _until = 0f;
            _arcDue = 0f;
            if (_hum != null) _hum.Stop();
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            bool firing = Time.time < _until;
            _spin = Mathf.MoveTowards(_spin, firing ? 1f : 0f, dt / (firing ? spinUp : windDown));

            foreach (Ring ring in rings)
                if (ring.part != null) ring.part.Rotate(0f, 0f, ring.speed * _spin * dt, Space.Self);
            Glow(firing);
            Hum();

            _arcDue = Mathf.Min(_arcDue + arcsPerSecond * _spin * dt, 3f);
            for (; _arcDue >= 1f; _arcDue -= 1f) Leap();
        }

        private void Glow(bool firing)
        {
            float shake = Random.Range(0.6f, 1f);
            _block ??= new MaterialPropertyBlock();
            foreach (Renderer part in glows)
            {
                if (part == null) continue;
                part.GetPropertyBlock(_block);
                _block.SetColor(EmissionId, glow * Mathf.Lerp(idleGlow, firing ? shake : 1f, _spin));
                part.SetPropertyBlock(_block);
            }
            if (flicker == null) return;
            flicker.enabled = firing;
            flicker.intensity = flickerIntensity * shake;
        }

        private void Hum()
        {
            if (_hum == null) return;
            _hum.volume = _humVolume * Mathf.Sqrt(_spin);
            _hum.pitch = Mathf.Lerp(pitch.x, pitch.y, _spin);
            if (_spin > 0f && !_hum.isPlaying) _hum.Play();
            else if (_spin <= 0f && _hum.isPlaying) _hum.Stop();
        }

        /// <summary>One small arc from a ring to the next one along.</summary>
        private void Leap()
        {
            if (bolt == null || rings.Length < 2) return;
            int i = Random.Range(0, rings.Length - 1);
            Ring from = rings[i], to = rings[i + 1];
            if (from.part == null || to.part == null) return;
            float angle = Random.value * Mathf.PI * 2f;
            ArcBolt.Play(bolt, Edge(from, angle), Edge(to, angle + Random.Range(-0.7f, 0.7f)), arcWidth, ArcLife, transform);
        }

        /// <summary>A point on a ring's edge. The angle is the gun's, not the ring's, so both ends face the same side.</summary>
        private Vector3 Edge(Ring ring, float angle)
        {
            Vector3 centre = transform.InverseTransformPoint(ring.part.position);
            return transform.TransformPoint(centre + new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * ring.radius);
        }
    }
}
