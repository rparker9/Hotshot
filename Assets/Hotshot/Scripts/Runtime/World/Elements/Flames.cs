using System;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Hotshot.World
{
    /// <summary>
    /// Flames, smoke and a flickering light, on anything: whoever burns says where each lick starts (Burn), every frame.
    /// The particles are in world space, so they trail behind something running. Used by a burning body and a GroundFire.
    /// </summary>
    public sealed class Flames : MonoBehaviour
    {
        private const float ClearOfEyes = 0.8f;   // m: none this close to the camera (your own body burning)

        [Tooltip("The licks (Hotshot/Fireball). Its emission is off: this gives them out.")]
        [SerializeField] private ParticleSystem flames;
        [Tooltip("The smoke above them. Empty = none.")]
        [SerializeField] private ParticleSystem smoke;
        [Tooltip("The light it casts. Empty = none.")]
        [SerializeField] private Light glow;
        [Tooltip("Licks a second, for something the size of a person. Higher = a fuller fire.")]
        [SerializeField, Min(0f)] private float flamesPerSecond = 100f;
        [Tooltip("Puffs of smoke a second.")]
        [SerializeField, Min(0f)] private float smokePerSecond = 8f;
        [Tooltip("Smallest and largest lick (m).")]
        [SerializeField] private Vector2 flameSize = new(0.28f, 0.54f);
        [Tooltip("Slowest and fastest they rise (m/s). Higher = taller flames.")]
        [SerializeField] private Vector2 rise = new(0.8f, 1.8f);

        private float _brightness, _flameDue, _smokeDue, _seed;

        private void Awake()
        {
            _seed = Random.value * 100f;
            if (glow != null) _brightness = glow.intensity;
            if (flames == null) Debug.LogError($"[Flames] {name}: no Flames particle system, so fire is invisible. Assign it.", this);
        }

        private void OnEnable()
        {
            _flameDue = _smokeDue = 0f;
            if (glow != null) glow.enabled = false;
        }

        /// <summary>Every frame while it burns. Strength 0..1; size 1 = a person; somewhere: a spot on what's burning.</summary>
        public void Burn(float strength, float size, Func<Vector3> somewhere)
        {
            if (flames == null || strength <= 0f) return;
            Camera view = Camera.main;
            float big = Mathf.Clamp(size, 0.75f, 1.6f), many = Mathf.Clamp(size, 0.5f, 3f);

            _flameDue = Mathf.Min(_flameDue + flamesPerSecond * many * strength * Time.deltaTime, 15f);
            for (; _flameDue >= 1f; _flameDue -= 1f)
                Emit(flames, somewhere(), Random.Range(rise.x, rise.y), Random.Range(flameSize.x, flameSize.y) * big, view);

            if (smoke == null) return;
            _smokeDue = Mathf.Min(_smokeDue + smokePerSecond * many * strength * Time.deltaTime, 3f);
            for (; _smokeDue >= 1f; _smokeDue -= 1f)
                Emit(smoke, somewhere() + Vector3.up * 0.4f, Random.Range(rise.x, rise.y) * 1.2f, Random.Range(0.35f, 0.6f) * big, view);
        }

        /// <summary>Every frame: the light, here, this strong (0 = off).</summary>
        public void Glow(Vector3 at, float strength)
        {
            if (glow == null) return;
            glow.enabled = strength > 0.01f;
            if (!glow.enabled) return;
            glow.transform.position = at;
            glow.intensity = _brightness * strength * Mathf.Lerp(0.65f, 1.15f, Mathf.PerlinNoise(Time.time * 9f, _seed));
        }

        private static void Emit(ParticleSystem system, Vector3 at, float speed, float size, Camera view)
        {
            if (view != null && (at - view.transform.position).sqrMagnitude < ClearOfEyes * ClearOfEyes) return;
            Vector2 aside = Random.insideUnitCircle * 0.25f;
            system.Emit(new ParticleSystem.EmitParams
            {
                position = at,
                velocity = new Vector3(aside.x, speed, aside.y),
                startSize = size,
            }, 1);
        }
    }
}
