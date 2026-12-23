using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// What dark energy looks like, balled up: a black, writhing ball with a violet edge, arcs spitting off it and a light.
    /// Bigger the more charge it holds. On the core (HavocCore) and the one growing at the gun.
    /// Looks only, on every machine; the ball and light are made in code.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DarkCoreLook : MonoBehaviour, IChargeLook
    {
        private const float FlareTime = 0.15f;                      // s
        private const float SpitTime = 0.1f, SpitWidth = 0.14f;     // s, share of its radius
        private const float StrainSpit = 2.5f;                      // times as many arcs, about to go off
        private static readonly Color LightColor = new(0.55f, 0.15f, 1f);
        private static readonly int FlareId = Shader.PropertyToID("_Flare");

        [Tooltip("The ball: a material with the Hotshot/Dark Core shader.")]
        [SerializeField] private Material material;
        [Tooltip("Its lightning (Prefabs/FX_Arc Dark).")]
        [SerializeField] private ArcBolt arc;
        [Tooltip("The ball's radius, from a tap to a full charge.")]
        [Unit("m")][SerializeField] private Vector2 size = new(0.2f, 0.35f);
        [Tooltip("Small arcs spitting off it, a second.")]
        [SerializeField, Min(0f)] private float spitPerSecond = 22f;
        [Tooltip("How bright its light gets as it flares.")]
        [SerializeField, Min(0f)] private float glow = 10f;
        [Tooltip("How far its light reaches, from a tap to a full charge.")]
        [Unit("m")][SerializeField] private Vector2 lightRange = new(3f, 6f);
        [Tooltip("The ball sits in front of this point (its +Z), clear of it however big it gets: at a gun's muzzle.")]
        [SerializeField] private bool inFront;

        private Transform _ball;
        private MeshRenderer _shown;
        private MaterialPropertyBlock _block;
        private Light _light;
        private Vector3? _at;   // drawn here, not where its object is
        private float _charge = 1f, _strain, _flare, _fade = 1f, _spitDue;

        public ArcBolt Arc => arc;
        /// <summary>The ball's radius at this charge (m).</summary>
        public float Radius => Mathf.Lerp(size.x, size.y, _charge);

        public void ShowCharge(float charge, float strain)
        {
            _charge = charge;
            _strain = strain;
            Apply();
        }

        /// <summary>Draw it here (world), wherever its object is, until told otherwise.</summary>
        public void ShowAt(Vector3 at)
        {
            _at = at;
            Apply();
        }

        /// <summary>Swells and burns bright for a moment.</summary>
        public void Flare() => _flare = 1f;

        /// <summary>How much of it is left as it collapses: 1 = all, 0 = nothing.</summary>
        public float Fade { get => _fade; set => _fade = value; }

        private void Awake()
        {
            if (arc == null)
                Debug.LogError($"[DarkCoreLook] {name}: no Arc, so its lightning is invisible. Assign Prefabs/FX_Arc Dark on the prefab.", this);
            if (material == null)
                Debug.LogError($"[DarkCoreLook] {name}: no Material, so the ball is invisible. Assign Materials/Weapons/Dark Core on the prefab.", this);
            else
            {
                GameObject ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                ball.name = "Ball";
                DestroyImmediate(ball.GetComponent<Collider>());   // looks only: nothing may hit it, not even this step
                _ball = ball.transform;
                _ball.SetParent(transform, false);
                _shown = ball.GetComponent<MeshRenderer>();
                _shown.sharedMaterial = material;
                _shown.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _block = new MaterialPropertyBlock();
            }
            _light = new GameObject("Light").AddComponent<Light>();
            _light.transform.SetParent(transform, false);
            _light.type = LightType.Point;
            _light.color = LightColor;
            _light.shadows = LightShadows.None;
        }

        private void OnEnable()   // pooled: as new each time
        {
            _strain = _flare = _spitDue = 0f;
            _fade = 1f;
            _at = null;
            Apply();
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            _flare = Mathf.MoveTowards(_flare, 0f, dt / FlareTime);
            if (_strain > 0f && Random.value < dt * Mathf.Lerp(8f, 25f, _strain)) _flare = 1f;   // straining to get out
            Apply();

            _spitDue = Mathf.Min(_spitDue + spitPerSecond * _fade * Mathf.Lerp(1f, StrainSpit, _strain) * dt, 4f);
            for (; _spitDue >= 1f; _spitDue -= 1f)
            {
                Vector3 way = Random.onUnitSphere, from = Middle;
                ArcBolt.Play(arc, from + way * (Radius * 0.8f), from + way * (Radius * Random.Range(1.9f, 3.6f)),
                             Radius * SpitWidth, SpitTime, _light.transform);   // it's always in the middle
            }
        }

        /// <summary>Where the ball is drawn.</summary>
        public Vector3 Middle => _at ?? (inFront ? transform.position + transform.forward * (Radius * 1.3f) : transform.position);

        private void Apply()
        {
            if (_ball != null)
            {
                _ball.position = Middle;
                _ball.localScale = Vector3.one * (Radius * 2f * _fade * (1f + 0.45f * _flare));
                _block.SetFloat(FlareId, _flare);
                _shown.SetPropertyBlock(_block);
            }
            if (_light == null) return;
            _light.transform.position = Middle;
            _light.range = Mathf.Lerp(lightRange.x, lightRange.y, _charge);
            _light.intensity = glow * _fade * Mathf.Lerp(0.3f, 1f, _flare) * Random.Range(0.7f, 1f);
        }
    }
}
