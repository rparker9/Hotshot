using System.Collections.Generic;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// The orb's looks, on every machine: a violet bubble that bends what's behind it (Hotshot/Zero-G Orb), particles drifting up
    /// inside, a light, and rings on the ground right below (Hotshot/Zero-G Rings). Whatever it swallows makes it bulge and ripple:
    /// each machine sees that for itself, nothing is sent. Against a wall it presses flat (the wall is synced). It shivers faster
    /// and faster before it bursts.
    /// </summary>
    public sealed partial class ZeroGOrb
    {
        private const float FlickerTime = 0.75f;   // s at the end: the warning that everything is about to drop
        private const float BurstLife = 3f;        // s
        private const int Ripples = 4;             // at once; as in the shader
        private const float LookEvery = 0.1f;      // s between looks at what it touches
        private const float Again = 1f;            // s something has to be out of it to make another ripple
        private const float RingHeight = 3f;       // m above and below the ground they're drawn: slopes and steps
        private static readonly Vector2 RippleMass = new(20f, 2000f);      // kg: from a small ripple to a big one
        private static readonly Vector2 RippleSize = new(0.05f, 0.16f);    // of its size
        private static readonly Vector2 RingFade = new(3f, 12f);           // m above the ground: full, gone
        private static readonly Color LightColor = new(0.6f, 0.25f, 1f);

        private static readonly int FadeId = Shader.PropertyToID("_Fade");
        private static readonly int ShiverId = Shader.PropertyToID("_Shiver");
        private static readonly int PressId = Shader.PropertyToID("_Press");
        private static readonly int WallId = Shader.PropertyToID("_Wall");
        private static readonly int HitsId = Shader.PropertyToID("_Hits");
        private static readonly int HitPowerId = Shader.PropertyToID("_HitPower");
        private static readonly int ReachId = Shader.PropertyToID("_Reach");
        private static readonly int HeightId = Shader.PropertyToID("_Height");
        private static Mesh _sphere;

        [Header("Looks")]
        [Tooltip("The bubble: a material with the Hotshot/Zero-G Orb shader. Colours, bending and wobble are on it.")]
        [SerializeField] private Material material;
        [Tooltip("The rings on the ground below: a material with the Hotshot/Zero-G Rings shader.")]
        [SerializeField] private Material ringMaterial;
        [Tooltip("The particles rising inside: a material with the Hotshot/Gravity Well Spark shader.")]
        [SerializeField] private Material moteMaterial;
        [Tooltip("Particles inside, per second, while it's empty. Each thing it carries adds to them. Higher = denser.")]
        [Unit("1/s")][SerializeField, Min(0f)] private float motesPerSecond = 40f;
        [Tooltip("Played as it bursts (made for a Radius of 3 m). Empty = none.")]
        [SerializeField] private GameObject burst;
        [Tooltip("How bright its light is.")]
        [SerializeField, Min(0f)] private float glow = 4f;

        private Material _skin, _rings;   // its own copies
        private Transform _bubble, _ground;
        private ParticleSystem _motes;
        private Light _light;
        private readonly Vector4[] _hits = new Vector4[Ripples];   // where on it (length 1), how long ago (s)
        private Vector4 _hitPower;
        private int _nextHit, _touching;
        private readonly Dictionary<IWorldBody, float> _seen = new();   // when it last touched them
        private float _moteDue, _lookDue, _endAge, _flicker, _wallAge, _ringFade;

        private void BuildLooks()
        {
            if (material == null || !material.HasProperty(ShiverId))
                Debug.LogError($"[ZeroGOrb] {name}: Material is {Wrong(material, "Zero-G Orb")}, so the bubble is invisible. Assign " +
                               "Materials/Weapons/ZeroGOrb on the prefab.", this);
            else
                _bubble = Show("Bubble", Sphere(), _skin = new Material(material), order: 0);

            if (ringMaterial == null || !ringMaterial.HasProperty(ReachId))
                Debug.LogError($"[ZeroGOrb] {name}: Ring Material is {Wrong(ringMaterial, "Zero-G Rings")}, so there are no rings below it. " +
                               "Assign Materials/Weapons/ZeroGRings on the prefab.", this);
            else
            {
                _ground = Show("Rings", Resources.GetBuiltinResource<Mesh>("Cube.fbx"), _rings = new Material(ringMaterial), order: 1);
                float reach = radius * 1.4f;
                _ground.localScale = new Vector3(reach * 2f, RingHeight * 2f, reach * 2f);   // the shader goes by the box
                _rings.SetFloat(ReachId, reach);
                _rings.SetFloat(HeightId, RingHeight);
                _rings.SetFloat(FadeId, 0f);
            }

            if (moteMaterial == null)
                Debug.LogError($"[ZeroGOrb] {name}: no Mote Material, so nothing rises inside it. Assign Materials/Weapons/ZeroGMote on the prefab.", this);
            else
            {
                _motes = FieldParticles.Make(transform, "Motes", moteMaterial, gravity: 0f);
                _motes.GetComponent<ParticleSystemRenderer>().sortingOrder = 1;   // over the skin, whose bent view would hide them
            }
            _light = new GameObject("Light").AddComponent<Light>();
            _light.transform.SetParent(transform, false);
            _light.type = LightType.Point;
            _light.color = LightColor;
            _light.shadows = LightShadows.None;
            Apply(1f);
        }

        private static string Wrong(Material one, string shader) =>
            one == null ? "empty" : $"'{one.name}', which isn't a Hotshot/{shader} one";

        private Transform Show(string label, Mesh mesh, Material with, int order)
        {
            var shown = new GameObject(label);
            shown.transform.SetParent(transform, false);
            shown.AddComponent<MeshFilter>().sharedMesh = mesh;
            var drawn = shown.AddComponent<MeshRenderer>();
            drawn.sharedMaterial = with;
            drawn.sortingOrder = order;
            drawn.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            drawn.receiveShadows = false;
            return shown.transform;
        }

        public override void OnDestroy()
        {
            if (_skin != null) Destroy(_skin);
            if (_rings != null) Destroy(_rings);
            base.OnDestroy();
        }

        private void Update()
        {
            if (!IsSpawned) return;
            float dt = Time.deltaTime;
            _age += dt;
            if (IsServer) ServerMove(dt);

            for (int i = 0; i < Ripples; i++) _hits[i].w += dt;
            _lookDue -= dt;
            if (_lookDue <= 0f)
            {
                _lookDue = LookEvery;
                LookForTouched();
            }

            float shown = 1f;
            if (_ending.Value)
            {
                _endAge += dt;
                float late = Mathf.Clamp01(_endAge / FlickerTime);
                _flicker += dt * Mathf.Lerp(15f, 70f, late);
                shown = 1f - Mathf.Lerp(0.35f, 0.8f, late) * (0.5f + 0.5f * Mathf.Sin(_flicker));
            }
            if (_wall.Value != Vector3.zero) _wallAge += dt;
            ShowRings(dt, shown);
            Apply(shown);
            if (_motes != null && !_ending.Value) Rise(dt);
        }

        private void Apply(float shown)
        {
            _light.range = Radius * 2.5f;
            _light.intensity = glow * shown;
            if (_bubble == null) return;
            _bubble.localScale = Vector3.one * Radius;
            _skin.SetFloat(FadeId, shown);
            _skin.SetFloat(ShiverId, Mathf.Clamp01(_endAge / FlickerTime));
            _skin.SetVectorArray(HitsId, _hits);
            _skin.SetVector(HitPowerId, _hitPower);

            // Against the wall: squashed a little too far, then settling
            Vector3 wall = _wall.Value;
            _skin.SetFloat(PressId, wall == Vector3.zero ? 0f : 1f - Mathf.Exp(-5f * _wallAge) * Mathf.Cos(12f * _wallAge));
            _skin.SetVector(WallId, new Vector4(wall.x, wall.y, wall.z, (heart - 0.05f) / Radius));   // just clear of it
        }

        // ---- What it swallows ----

        private void LookForTouched()
        {
            Vector3 middle = transform.position;
            int count;
            while ((count = Physics.OverlapSphereNonAlloc(middle, Radius, _overlap, ~0, QueryTriggerInteraction.Ignore)) == _overlap.Length)
                _overlap = new Collider[_overlap.Length * 2];   // full: there may be more
            _touching = 0;
            for (int i = 0; i < count; i++)
            {
                IWorldBody body = WorldBodies.Of(_overlap[i]);
                if (body == null || body.IsInside) continue;
                bool known = _seen.TryGetValue(body, out float last);
                if (known && last == Time.time) continue;   // another collider of the same one
                if (!known && Elements.Blocked(middle, body.Center)) continue;   // behind a wall: it isn't caught either
                _seen[body] = Time.time;
                _touching++;
                if (!known || Time.time - last > Again) Ripple(body);
            }
        }

        private void Ripple(IWorldBody body)
        {
            Vector3 way = body.Center - transform.position;
            way = way.sqrMagnitude > 0.0001f ? way.normalized : Vector3.up;
            float size = Mathf.InverseLerp(Mathf.Log(RippleMass.x), Mathf.Log(RippleMass.y), Mathf.Log(Mathf.Max(body.Mass, 1f)));
            _hits[_nextHit] = new Vector4(way.x, way.y, way.z, 0f);
            _hitPower[_nextHit] = Mathf.Lerp(RippleSize.x, RippleSize.y, size);
            _nextHit = (_nextHit + 1) % Ripples;   // the oldest makes way
        }

        // ---- The rest ----

        private void ShowRings(float dt, float shown)
        {
            if (_ground == null) return;
            bool found = FieldSweep.Ground(transform.position, RingFade.y, out Vector3 ground);
            if (found) _ground.position = ground;
            float wanted = found ? Mathf.InverseLerp(RingFade.y, RingFade.x, transform.position.y - ground.y) : 0f;
            _ringFade = Mathf.MoveTowards(_ringFade, wanted, dt * 3f);
            _rings.SetFloat(FadeId, _ringFade * shown);
        }

        private void Rise(float dt)
        {
            _moteDue += motesPerSecond * Mathf.Min(1f + 0.4f * _touching, 4f) * dt;
            for (; _moteDue >= 1f; _moteDue -= 1f)
                FieldParticles.Emit(_motes, transform.position + Random.insideUnitSphere * (Radius * 0.85f), Vector3.up * Random.Range(0.4f, 1.2f),
                                    Random.Range(0.6f, 1.4f), Random.Range(0.03f, 0.08f));
        }

        public override void OnNetworkDespawn()
        {
            if (_ending.Value && burst != null) FxPool.Play(burst, transform.position, Quaternion.identity, life: BurstLife);   // not as the game shuts down
        }

        /// <summary>A ball of radius 1, finer than Unity's, so its ripples are smooth. Shared.</summary>
        private static Mesh Sphere()
        {
            if (_sphere != null) return _sphere;
            const int Around = 96, Down = 48;
            var points = new Vector3[(Around + 1) * (Down + 1)];
            var corners = new int[Around * Down * 6];
            for (int y = 0, p = 0, c = 0; y <= Down; y++)
            {
                float lat = Mathf.PI * y / Down;
                for (int x = 0; x <= Around; x++, p++)
                {
                    float lon = 2f * Mathf.PI * x / Around;
                    points[p] = new Vector3(Mathf.Sin(lat) * Mathf.Cos(lon), Mathf.Cos(lat), Mathf.Sin(lat) * Mathf.Sin(lon));
                    if (y == Down || x == Around) continue;
                    int below = p + Around + 1;
                    corners[c++] = p; corners[c++] = p + 1; corners[c++] = below;       // clockwise from outside: Unity's front
                    corners[c++] = p + 1; corners[c++] = below + 1; corners[c++] = below;
                }
            }
            _sphere = new Mesh { name = "Zero-G Bubble", vertices = points, triangles = corners, hideFlags = HideFlags.HideAndDontSave };
            _sphere.bounds = new Bounds(Vector3.zero, Vector3.one * 3f);   // it bulges past its size
            return _sphere;
        }
    }
}
