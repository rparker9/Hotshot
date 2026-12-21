using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// What a gravity well looks like, on every machine: pulses rushing inward (a ring over the ground, streaks, haze, a
    /// dark centre, the view bent toward it), the first the brightest; a glint on each thing as it's caught, sparks as
    /// it's let go. Looks only: it finds what's caught by itself, so nothing is sent for it.
    ///
    /// GravityWell makes one as it spawns. It's an object of its own, so it can fade out after the well is gone.
    /// </summary>
    public sealed class GravityWellView : MonoBehaviour
    {
        private const float LaterPulses = 0.6f;    // brightness, next to the first
        private const float NearGround = 0.6f;     // how many of the streaks run along the ground
        private const float GlintTime = 0.18f;     // s
        private const float SparkTime = 0.7f;      // s, at most
        private const int SparksEach = 6;

        private static readonly int RadiusId = Shader.PropertyToID("_Radius");
        private static readonly int PulseId = Shader.PropertyToID("_Pulse");
        private static readonly int PulseIndexId = Shader.PropertyToID("_PulseIndex");
        private static readonly int PowerId = Shader.PropertyToID("_Power");
        private static readonly int AgeId = Shader.PropertyToID("_Age");
        private static readonly int FadeId = Shader.PropertyToID("_Fade");

        private static Collider[] _overlap = new Collider[128];

        private readonly HashSet<IWorldBody> _caught = new();
        private Material _body;                    // its own copy; null = none assigned
        private ParticleSystem _streaks, _glints;  // null = no material assigned
        private float _radius, _lift, _pulseLength, _fadeOutTime;
        private int _pulses, _streaksPerPulse;
        private int _pulse = -1;
        private float _age, _releasedAt = -1f;

        /// <summary>Starts one. The pulses are stretched or squeezed a little so a whole number of them fits the duration.</summary>
        public static GravityWellView Create(GravityWell well, float lift, float duration, Material body, Material spark,
                                             float pulseTime, int streaksPerPulse, float fadeOutTime)
        {
            var view = new GameObject($"{well.name} View").AddComponent<GravityWellView>();
            view.transform.position = well.Middle;
            view._radius = well.Radius;
            view._lift = lift;
            view._pulses = Mathf.Max(1, Mathf.RoundToInt(duration / pulseTime));
            view._pulseLength = duration / view._pulses;
            view._streaksPerPulse = streaksPerPulse;
            view._fadeOutTime = fadeOutTime;
            view.BuildBody(well, body);
            view.BuildParticles(well, spark);
            view.Show();
            return view;
        }

        /// <summary>The well has let go: throw sparks, fade out, then go.</summary>
        public void Release()
        {
            if (_releasedAt >= 0f) return;
            _releasedAt = _age;
            if (_glints == null) return;
            foreach (IWorldBody body in _caught)
            {
                if (body is Object thing && thing == null) continue;   // gone meanwhile
                for (int i = 0; i < SparksEach; i++)
                    Emit(_glints, body.Center, Random.onUnitSphere * Random.Range(1f, 3.5f), Random.Range(0.3f, SparkTime), Random.Range(0.04f, 0.1f));
            }
        }

        private void OnDestroy()
        {
            if (_body != null) Destroy(_body);
        }

        private void Update()
        {
            _age += Time.deltaTime;
            Show();
            if (_releasedAt >= 0f && _age - _releasedAt >= Mathf.Max(_fadeOutTime, SparkTime)) Destroy(gameObject);
        }

        private void Show()
        {
            bool released = _releasedAt >= 0f;
            int pulse = Mathf.Min((int)(_age / _pulseLength), _pulses - 1);   // over time: the last one stays finished
            if (pulse != _pulse && !released)
            {
                _pulse = pulse;
                RushIn();
            }
            if (_body == null) return;
            _body.SetFloat(PulseId, Mathf.Clamp01(_age / _pulseLength - _pulse));
            _body.SetFloat(PulseIndexId, _pulse);
            _body.SetFloat(PowerId, _pulse == 0 ? 1f : LaterPulses);
            _body.SetFloat(AgeId, _age);
            _body.SetFloat(FadeId, released ? Mathf.Clamp01(1f - (_age - _releasedAt) / _fadeOutTime) : 1f);
        }

        /// <summary>A pulse's streaks: from the edge to the middle, most along the ground, the rest from the air above.</summary>
        private void RushIn()
        {
            if (_streaks == null) return;
            float ground = -Mathf.Clamp01(_lift / _radius);   // how far down the ground is, as a direction from the middle
            for (int i = 0; i < _streaksPerPulse; i++)
            {
                float up = Random.value < NearGround ? ground + Random.Range(0.02f, 0.15f) : Random.Range(ground + 0.15f, 1f);
                float turn = Random.Range(0f, 2f * Mathf.PI);
                float flat = Mathf.Sqrt(Mathf.Max(0f, 1f - up * up));
                var way = new Vector3(Mathf.Cos(turn) * flat, up, Mathf.Sin(turn) * flat);
                float from = _radius * Random.Range(0.6f, 1f);
                float time = _pulseLength * Random.Range(0.5f, 1f);
                Emit(_streaks, transform.position + way * from, way * (-0.95f * from / time), time, Random.Range(0.02f, 0.06f));
            }
        }

        private void FixedUpdate()
        {
            if (_releasedAt >= 0f) return;
            int count;
            while ((count = Physics.OverlapSphereNonAlloc(transform.position, _radius, _overlap, ~0, QueryTriggerInteraction.Ignore)) == _overlap.Length)
                _overlap = new Collider[_overlap.Length * 2];   // full: there may be more

            Camera eye = Camera.main;
            for (int i = 0; i < count; i++)
            {
                IWorldBody body = WorldBodies.Of(_overlap[i]);
                if (body == null || (body.Center - transform.position).sqrMagnitude > _radius * _radius || !_caught.Add(body)) continue;
                if (_glints == null || eye == null) continue;

                // On the side facing the camera, so it isn't hidden inside the thing. Not on what the camera is in (you).
                Bounds bounds = _overlap[i].bounds;
                Vector3 from = eye.transform.position;
                if (bounds.SqrDistance(from) < 0.25f) continue;
                Emit(_glints, bounds.ClosestPoint(from), Vector3.zero, GlintTime, Mathf.Clamp(bounds.size.magnitude, 0.6f, 2f));
            }
        }

        // ============================================================
        // BUILDING IT
        // ============================================================

        private void BuildBody(GravityWell well, Material material)
        {
            if (material == null || !material.HasProperty(PulseId))
            {
                string wrong = material == null ? "is empty" : $"('{material.name}') isn't a gravity well's";
                Debug.LogError($"[GravityWell] {well.name}: Material {wrong}, so only its sparks show. Make one with the " +
                               "Hotshot/Gravity Well shader and assign it on the prefab.", well);
                return;
            }
            GameObject ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            ball.name = "Body";
            DestroyImmediate(ball.GetComponent<Collider>());   // looks only: nothing may hit it, not even this step
            ball.transform.SetParent(transform, false);
            ball.transform.localScale = Vector3.one * (_radius * 2.06f);   // so its flat faces stay outside the true sphere

            _body = new Material(material);   // its own copy: each well pulses by itself
            _body.SetFloat(RadiusId, _radius);
            var shown = ball.GetComponent<MeshRenderer>();
            shown.sharedMaterial = _body;
            shown.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            shown.receiveShadows = false;
        }

        private void BuildParticles(GravityWell well, Material material)
        {
            if (material == null)
            {
                Debug.LogError($"[GravityWell] {well.name}: no Spark Material, so it has no streaks, glints or sparks. Make one with the " +
                               "Hotshot/Gravity Well Spark shader and assign it on the prefab.", well);
                return;
            }
            _streaks = MakeParticles("Streaks", material, gravity: 0f);
            var drawn = _streaks.GetComponent<ParticleSystemRenderer>();
            drawn.renderMode = ParticleSystemRenderMode.Stretch;
            drawn.lengthScale = 1f;
            drawn.velocityScale = 0.06f;   // m long per m/s
            _glints = MakeParticles("Glints", material, gravity: 0.5f);
        }

        /// <summary>A particle system that only shows what Emit gives it.</summary>
        private ParticleSystem MakeParticles(string label, Material material, float gravity)
        {
            var holder = new GameObject(label);
            holder.transform.SetParent(transform, false);
            var particles = holder.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = particles.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 2000;
            main.gravityModifier = gravity;
            ParticleSystem.EmissionModule emission = particles.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = particles.shape;
            shape.enabled = false;

            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                         new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(1f, 0.5f), new GradientAlphaKey(0f, 1f) });
            ParticleSystem.ColorOverLifetimeModule color = particles.colorOverLifetime;
            color.enabled = true;
            color.color = fade;

            var drawn = holder.GetComponent<ParticleSystemRenderer>();
            drawn.sharedMaterial = material;
            drawn.maxParticleSize = 2f;   // of the screen: a glint close up isn't shrunk
            drawn.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            drawn.receiveShadows = false;
            particles.Play();
            return particles;
        }

        private static void Emit(ParticleSystem particles, Vector3 at, Vector3 velocity, float time, float size) =>
            particles.Emit(new ParticleSystem.EmitParams
            {
                position = at,
                velocity = velocity,
                startLifetime = time,
                startSize = size,
                startColor = Color.white,
            }, 1);
    }
}
