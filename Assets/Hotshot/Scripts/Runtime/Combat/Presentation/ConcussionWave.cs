using System.Collections.Generic;
using UnityEngine;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>
    /// What a wave shot looks like (the Concusser's), on every machine, from the shooter's eye (the cone that hits):
    ///   - the wave: a thick wedge the cone's shape sweeping out over Sweep Time, rough-edged and shimmering, leaving a
    ///     fading trail, and a flash where it passes through surfaces (one volume, the Hotshot/Concussion Wave shader);
    ///   - dust kicked up where the cone meets the ground or walls, thrown along the shot as the wave gets there
    ///     (particles, the Hotshot/Dust shader).
    /// Looks only. One per shooter (Of), replayed for each of their shots (WaveShot); it goes when the shooter does.
    /// </summary>
    public sealed class ConcussionWave : MonoBehaviour
    {
        private const float StartRadius = 0.3f;    // m from the eye when it appears
        private const float Reach = 1.06f;         // the sphere drawn, next to the cone's length
        private const float FlashTail = 0.35f;     // s the volume stays on after the sweep, at least, for the flash to fade
        private const float TrailFades = 3f;       // trail times after the sweep until the trail is gone (5% left)
        private const int RaysAcross = 15, RaysUp = 5;    // the fan that finds where the cone meets surfaces
        private const float DustMost = 7f, DustLeast = 2f;   // puffs per spot at Density 1: point-blank, at the far end
        private const float GritMost = 6f, GritLeast = 1f;   // specks per spot at Grit 1

        private static readonly int ScaleId = Shader.PropertyToID("_Scale");
        private static readonly int HalfWideId = Shader.PropertyToID("_HalfWide");
        private static readonly int HalfTallId = Shader.PropertyToID("_HalfTall");
        private static readonly int LengthId = Shader.PropertyToID("_Length");
        private static readonly int StartId = Shader.PropertyToID("_Start");
        private static readonly int SweepId = Shader.PropertyToID("_Sweep");
        private static readonly int AgeId = Shader.PropertyToID("_Age");
        private static readonly int RadiusId = Shader.PropertyToID("_Radius");
        private static readonly int TrailTimeId = Shader.PropertyToID("_TrailTime");
        private static readonly RaycastHit[] Hits = new RaycastHit[16];

        private struct Spot   // where the cone meets a surface: dust, once the wave gets there
        {
            public Vector3 Point, Normal;
            public float Distance, At;
        }

        private readonly List<Spot> _spots = new();
        private MeshRenderer _shown;
        private MaterialPropertyBlock _block;
        private ParticleSystem _dust, _grit;
        private Material _dustMaterial;
        private WaveDust _settings;
        private Vector3 _way;
        private float _length, _time, _tail, _halfWide, _age = -1f;
        private Transform _owner;

        private static readonly Dictionary<Transform, ConcussionWave> _byShooter = new();

        /// <summary>This shooter's wave, made the first time they fire one.</summary>
        public static ConcussionWave Of(Transform shooter)
        {
            if (_byShooter.TryGetValue(shooter, out ConcussionWave wave) && wave != null) return wave;
            wave = Create($"{shooter.name} Wave");
            wave._owner = shooter;
            _byShooter[shooter] = wave;
            return wave;
        }

        public static ConcussionWave Create(string label)
        {
            GameObject ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            ball.name = label;
            DestroyImmediate(ball.GetComponent<Collider>());   // looks only
            var wave = ball.AddComponent<ConcussionWave>();
            wave._shown = ball.GetComponent<MeshRenderer>();
            wave._shown.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            wave._shown.receiveShadows = false;
            wave._shown.enabled = false;
            wave._block = new MaterialPropertyBlock();
            return wave;
        }

        /// <summary>
        /// Sweep once, from the eye along that way (length 1). Width and height: the cone's, edge to edge (°). Either
        /// material may be missing: that part isn't drawn. Dust settings: how much, how big (missing = no dust).
        /// Shooter: whose colliders the dust ignores.
        /// </summary>
        public void Play(Material material, Material dust, WaveDust dustSettings, Vector3 eye, Vector3 way, float length, float width, float height,
                         float time, Transform shooter)
        {
            if (way == Vector3.zero) return;
            _way = way.normalized;
            _length = Mathf.Max(length, StartRadius + 0.1f);
            _time = Mathf.Max(time, 0.01f);
            transform.SetPositionAndRotation(eye, Quaternion.LookRotation(_way));
            transform.localScale = Vector3.one * (_length * 2f * Reach);

            _shown.sharedMaterial = material;
            float trail = material != null && material.HasProperty(TrailTimeId) ? material.GetFloat(TrailTimeId) : 0f;
            _tail = Mathf.Max(FlashTail, trail * TrailFades);   // the far end is passed last: its trail fades after the sweep
            float halfWide = Mathf.Tan(width * 0.5f * Mathf.Deg2Rad), halfTall = Mathf.Tan(height * 0.5f * Mathf.Deg2Rad);
            _halfWide = halfWide;
            _block.SetFloat(ScaleId, _length * 2f * Reach);   // object space (radius 0.5) back to metres
            _block.SetFloat(HalfWideId, halfWide);
            _block.SetFloat(HalfTallId, halfTall);
            _block.SetFloat(LengthId, _length);
            _block.SetFloat(StartId, StartRadius);
            _block.SetFloat(SweepId, _time);

            _spots.Clear();
            _settings = dustSettings;
            if (dust != null && _settings != null)
            {
                if (_dust == null || _dustMaterial != dust) MakeDust(dust);
                Tune(_dust, _settings.drag, _settings.growth);
                FindSpots(eye, halfWide, halfTall, shooter);
            }
            _age = 0f;
            Show();
        }

        private void OnDestroy()
        {
            if (_owner is not null && _byShooter.TryGetValue(_owner, out ConcussionWave mine) && mine == this)
                _byShooter.Remove(_owner);
            if (_dust != null) Destroy(_dust.gameObject);
            if (_grit != null) Destroy(_grit.gameObject);
        }

        private void Update()
        {
            if (_owner is not null && _owner == null)   // the shooter is gone (despawned, scene unloaded)
            {
                Destroy(gameObject);
                return;
            }
            if (_age < 0f) return;
            _age += Time.deltaTime;
            Show();
        }

        private void Show()
        {
            for (int i = _spots.Count - 1; i >= 0; i--)
                if (_age >= _spots[i].At)
                {
                    KickUp(_spots[i]);
                    _spots.RemoveAt(i);
                }

            if (_age >= _time + _tail)
            {
                _shown.enabled = false;
                _age = -1f;
                return;
            }
            _block.SetFloat(AgeId, _age);
            _block.SetFloat(RadiusId, RadiusAt(_age));
            _shown.SetPropertyBlock(_block);
            _shown.enabled = _shown.sharedMaterial != null;
        }

        /// <summary>How far out the front is (m): fast out of the gun, slowing at the end (the shader inverts this).</summary>
        private float RadiusAt(float age)
        {
            float done = Mathf.Clamp01(age / _time);
            return Mathf.Lerp(StartRadius, _length, 1f - (1f - done) * (1f - done));
        }

        /// <summary>When (s) the front gets this far: the inverse of RadiusAt.</summary>
        private float ReachedAt(float distance)
        {
            float t = Mathf.Clamp01((distance - StartRadius) / (_length - StartRadius));
            return (1f - Mathf.Sqrt(1f - t)) * _time;
        }

        // ============================================================
        // DUST
        // ============================================================

        /// <summary>Where the cone meets surfaces: a fan of rays across its oval, from the eye.</summary>
        private void FindSpots(Vector3 eye, float halfWide, float halfTall, Transform shooter)
        {
            for (int y = 0; y < RaysUp; y++)
            for (int x = 0; x < RaysAcross; x++)
            {
                float across = x / (RaysAcross - 1f) * 2f - 1f;
                float up = y / (RaysUp - 1f) * 2f - 1f;
                if (across * across + up * up > 1.05f) continue;   // the oval's corners
                Vector3 local = new Vector3(across * halfWide * 0.9f, up * halfTall * 0.9f, 1f).normalized;
                if (!FirstHit(eye, transform.rotation * local, _length, shooter, out RaycastHit hit)) continue;
                _spots.Add(new Spot { Point = hit.point, Normal = hit.normal, Distance = hit.distance, At = ReachedAt(hit.distance) });
            }
        }

        /// <summary>
        /// Where the wave hits a surface: a cloud (overlapping puffs of every size, spread over this ray's share of the
        /// footprint so neighbours merge, the big ones low and slow, the small ones quick), and grit thrown further.
        /// All of it bursts out along the shot and brakes hard (the particle systems' drag).
        /// </summary>
        private void KickUp(in Spot spot)
        {
            if (_dust == null) return;
            float near = 1f - spot.Distance / _length;
            Vector3 along = Vector3.ProjectOnPlane(_way, spot.Normal);
            along = along.sqrMagnitude > 1e-4f ? along.normalized : Vector3.zero;
            Vector3 side = Vector3.Cross(spot.Normal, along.sqrMagnitude > 0f ? along : Vector3.Cross(spot.Normal, Vector3.right)).normalized;
            Vector3 flat = Vector3.Cross(side, spot.Normal);
            float share = Mathf.Max(spot.Distance * _halfWide * 2f / (RaysAcross - 1), 0.3f);   // gap to the next ray (m)
            WaveDust s = _settings;
            float burst = s.burstSpeed * Mathf.Lerp(0.33f, 1f, near);   // m/s out of the hit: harder close in

            int puffs = Count(Mathf.Lerp(DustLeast, DustMost, near) * s.density);
            for (int i = 0; i < puffs; i++)
            {
                float big = Mathf.Pow(Random.value, Mathf.Lerp(4f, 1f, s.bigPuffs));   // mostly small, unless Big Puffs
                float size = Mathf.Lerp(s.sizeMin, Mathf.Max(s.sizeMax, s.sizeMin), big) * (0.8f + 0.3f * near);
                Vector2 spread = Random.insideUnitCircle * share;
                Vector3 at = spot.Point + side * spread.x + flat * spread.y + spot.Normal * (size * 0.3f);
                Vector3 throwIt = (along * Random.Range(0.4f, 1f) + side * Random.Range(-0.5f, 0.5f)) * burst
                                + spot.Normal * Random.Range(0.6f, 2.2f) * burst * 0.35f;
                throwIt *= Mathf.Lerp(1.2f, 0.45f, big);           // big puffs roll, small ones fly
                float shade = Random.Range(0.8f, 1.1f);
                Emit(_dust, at, throwIt, s.lifetime * Random.Range(0.8f, 1.2f) * Mathf.Lerp(1f, 1.33f, big), size,
                     new Color(shade, shade, shade, Random.Range(0.6f, 1f)));
            }

            if (_grit == null) return;
            int specks = Count(Mathf.Lerp(GritLeast, GritMost, near) * s.grit);
            for (int i = 0; i < specks; i++)
            {
                Vector3 throwIt = (along + Random.insideUnitSphere * 0.5f) * (burst * Random.Range(0.8f, 1.6f))
                                + spot.Normal * Random.Range(2f, 6f);
                float shade = Random.Range(0.35f, 0.6f);
                Emit(_grit, spot.Point + spot.Normal * 0.05f, throwIt, Random.Range(0.5f, 1f), Random.Range(0.04f, 0.1f),
                     new Color(shade, shade * 0.95f, shade * 0.85f, 1f));
            }
        }

        /// <summary>A whole number of particles for this many on average (2.4 = 2, or 3 two times in five).</summary>
        private static int Count(float average) =>
            Mathf.FloorToInt(average) + (Random.value < average - Mathf.Floor(average) ? 1 : 0);

        private static void Emit(ParticleSystem particles, Vector3 at, Vector3 velocity, float time, float size, Color tint) =>
            particles.Emit(new ParticleSystem.EmitParams
            {
                position = at,
                velocity = velocity,
                startLifetime = time,
                startSize = size,
                startColor = tint,
            }, 1);

        private void MakeDust(Material material)
        {
            if (_dust != null) Destroy(_dust.gameObject);
            if (_grit != null) Destroy(_grit.gameObject);
            _dustMaterial = material;

            // The cloud: grows as it slows, thins out at the end
            _dust = Particles($"{name} Dust", material, gravity: -0.02f);
            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                         new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.05f), new GradientAlphaKey(0.8f, 0.45f), new GradientAlphaKey(0f, 1f) });
            ParticleSystem.ColorOverLifetimeModule color = _dust.colorOverLifetime;
            color.color = fade;

            // Grit: small specks, falling, braking less
            _grit = Particles($"{name} Grit", material, gravity: 1.2f);
            Tune(_grit, drag: 1.5f, growTo: 1f);
            var gritFade = new Gradient();
            gritFade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                             new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) });
            ParticleSystem.ColorOverLifetimeModule gritColor = _grit.colorOverLifetime;
            gritColor.color = gritFade;
        }

        /// <summary>A particle system for dust or grit: shown only what KickUp emits, with the custom streams the
        /// Hotshot/Dust shader reads. Tune sets how it brakes and swells.</summary>
        private static ParticleSystem Particles(string label, Material material, float gravity)
        {
            ParticleSystem particles = FieldParticles.Make(null, label, material, gravity);
            ParticleSystem.MainModule main = particles.main;
            main.maxParticles = 3000;
            ParticleSystem.LimitVelocityOverLifetimeModule brake = particles.limitVelocityOverLifetime;
            brake.enabled = true;
            brake.limit = 1000f;   // no cap: only drag
            brake.multiplyDragByParticleSize = false;
            brake.multiplyDragByParticleVelocity = true;   // fast ones brake hardest: a burst, then it hangs
            ParticleSystem.SizeOverLifetimeModule grow = particles.sizeOverLifetime;
            grow.enabled = true;
            var drawn = particles.GetComponent<ParticleSystemRenderer>();
            drawn.SetActiveVertexStreams(new List<ParticleSystemVertexStream>
            {
                ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Color,
                ParticleSystemVertexStream.UV, ParticleSystemVertexStream.StableRandomX, ParticleSystemVertexStream.AgePercent,
            });
            drawn.sortMode = ParticleSystemSortMode.Distance;
            return particles;
        }

        /// <summary>How hard it brakes, and how much each particle swells over its life (× its start size).</summary>
        private static void Tune(ParticleSystem particles, float drag, float growTo)
        {
            ParticleSystem.LimitVelocityOverLifetimeModule brake = particles.limitVelocityOverLifetime;
            brake.drag = drag;
            ParticleSystem.SizeOverLifetimeModule grow = particles.sizeOverLifetime;
            float start = Mathf.Min(0.5f, growTo);
            grow.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, start, 0f, (growTo - start) * 3f), new Keyframe(1f, growTo, 0f, 0f)));
        }

        /// <summary>The first thing on this ray, not counting the shooter or anything see-through (triggers).</summary>
        private static bool FirstHit(Vector3 from, Vector3 way, float length, Transform shooter, out RaycastHit first)
        {
            first = default;
            int count = Physics.RaycastNonAlloc(from, way, Hits, length, ~0, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                if (Hits[i].distance >= nearest) continue;
                if (shooter != null && Hits[i].collider.transform.IsChildOf(shooter)) continue;
                nearest = Hits[i].distance;
                first = Hits[i];
            }
            return nearest < float.MaxValue;
        }
    }
}
