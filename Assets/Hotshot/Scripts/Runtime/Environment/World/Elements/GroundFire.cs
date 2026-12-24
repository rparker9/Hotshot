using System.Collections.Generic;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// The fires on the ground. Each machine shows its own copies (nothing synced but where they start: Elements sends
    /// that), and the SERVER heats whatever stands in them, except a burning body in its own trail. Past Max Ground Fires the oldest
    /// goes out first, on every machine alike.
    /// </summary>
    public sealed class GroundFire : MonoBehaviour
    {
        private const float HeatStep = 0.25f;   // s
        private const float FadeTime = 1f;      // s of dying down at the end
        private const float FlameLife = 1.5f;   // s for the last smoke to clear

        /// <summary>Server: one that heats.</summary>
        private struct Lit
        {
            public Elements Spares;   // the burning body that left it, or null
            public Vector3 At;
            public float Until;
            public Elements.Lighter Lighter;
        }

        private static readonly List<GroundFire> Shown = new();
        private static readonly List<Lit> Heating = new();
        private static readonly List<Elements> Near = new();
        private static float s_heatDue;

        private Flames _flames;
        private System.Func<Vector3> _somewhere;
        private ElementSettings _settings;
        private float _until;

        /// <summary>EVERY MACHINE: a fire here.</summary>
        public static void Show(ElementSettings settings, Vector3 at, Vector3 normal)
        {
            if (settings.groundFire == null) return;   // ElementSettings' OnValidate says so
            while (Shown.Count > 0 && Shown.Count >= settings.maxGroundFires) Shown[0].Finish();
            GameObject go = FxPool.Play(settings.groundFire.gameObject, at, Quaternion.FromToRotation(Vector3.up, normal),
                                        life: settings.groundFireTime + FlameLife, waitsForRelease: true);
            go.GetComponent<GroundFire>().Begin(settings);
        }

        /// <summary>SERVER: it heats what stands in it.</summary>
        public static void ServerLit(ElementSettings settings, Vector3 at, in Elements.Lighter lighter, Elements spares)
        {
            while (Heating.Count > 0 && Heating.Count >= settings.maxGroundFires) Heating.RemoveAt(0);
            Heating.Add(new Lit { Spares = spares, At = at, Until = Time.time + settings.groundFireTime, Lighter = lighter });
        }

        /// <summary>SERVER: every physics step, from any body; it does its work once a Heat Step.</summary>
        internal static void ServerTick(ElementSettings settings)
        {
            if (Heating.Count == 0 || Time.time < s_heatDue) return;
            s_heatDue = Time.time + HeatStep;
            Heating.RemoveAll(fire => Time.time >= fire.Until);
            for (int i = 0; i < Heating.Count; i++)
            {
                Lit fire = Heating[i];
                Elements.Near(fire.At, settings.groundFireRadius, Near);
                foreach (Elements body in Near)
                    if (body != fire.Spares) body.ServerHeat(settings.groundFireHeat * HeatStep, fire.At, fire.Lighter);
            }
        }

        private void Awake()
        {
            _flames = GetComponent<Flames>();
            _somewhere = Somewhere;
            if (_flames == null) Debug.LogError($"[GroundFire] {name}: no Flames beside it, so it's invisible. Add one.", this);
        }

        private void Begin(ElementSettings settings)
        {
            _settings = settings;
            _until = Time.time + settings.groundFireTime;
            Shown.Add(this);
        }

        private void Update()
        {
            if (_settings == null || _flames == null) return;
            float strength = Mathf.Clamp01((_until - Time.time) / FadeTime);
            _flames.Burn(strength, 1f, _somewhere);
            _flames.Glow(transform.position + Vector3.up * 0.4f, strength);
        }

        private Vector3 Somewhere()
        {
            Vector2 flat = Random.insideUnitCircle * (_settings.groundFireRadius * 0.8f);
            return transform.TransformPoint(new Vector3(flat.x, 0.08f, flat.y));
        }

        private void Finish()
        {
            Shown.Remove(this);
            FxPool.Release(gameObject);
        }

        private void OnDisable()   // back in the pool
        {
            _settings = null;
            Shown.Remove(this);
        }

        // With domain reload off, statics survive between plays.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Shown.Clear();
            Heating.Clear();
            s_heatDue = 0f;
        }
    }
}
