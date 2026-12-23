using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// The orb's looks, on every machine (a first, rough version): a clear cyan bubble (Hotshot/Zero-G Orb), particles drifting up
    /// inside, a light. It flickers before it bursts.
    /// </summary>
    public sealed partial class ZeroGOrb
    {
        private const float FlickerTime = 0.75f;   // s at the end: the warning that everything is about to drop
        private const float BurstLife = 3f;        // s
        private static readonly Color LightColor = new(0.3f, 0.9f, 1f);
        private static readonly int FadeId = Shader.PropertyToID("_Fade");

        [Header("Looks")]
        [Tooltip("The bubble: a material with the Hotshot/Zero-G Orb shader.")]
        [SerializeField] private Material material;
        [Tooltip("The particles rising inside: a material with the Hotshot/Gravity Well Spark shader (cyan).")]
        [SerializeField] private Material moteMaterial;
        [Tooltip("Particles inside, per second. Higher = denser.")]
        [Unit("1/s")][SerializeField, Min(0f)] private float motesPerSecond = 40f;
        [Tooltip("Played as it bursts. Empty = none.")]
        [SerializeField] private GameObject burst;
        [Tooltip("How bright its light is.")]
        [SerializeField, Min(0f)] private float glow = 4f;

        private Transform _bubble;
        private MeshRenderer _shown;
        private MaterialPropertyBlock _block;
        private ParticleSystem _motes;
        private Light _light;
        private float _moteDue;

        private void BuildLooks()
        {
            if (material == null)
                Debug.LogError($"[ZeroGOrb] {name}: no Material, so the bubble is invisible. Make one with the Hotshot/Zero-G Orb shader " +
                               "and assign it on the prefab.", this);
            else
            {
                GameObject ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                ball.name = "Bubble";
                DestroyImmediate(ball.GetComponent<Collider>());   // looks only: nothing may hit it, not even this step
                _bubble = ball.transform;
                _bubble.SetParent(transform, false);
                _bubble.localScale = Vector3.one * (Radius * 2f);
                _shown = ball.GetComponent<MeshRenderer>();
                _shown.sharedMaterial = material;
                _shown.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _shown.receiveShadows = false;
                _block = new MaterialPropertyBlock();
            }
            if (moteMaterial == null)
                Debug.LogError($"[ZeroGOrb] {name}: no Mote Material, so nothing rises inside it. Assign Materials/Weapons/ZeroGMote on the prefab.", this);
            else
                _motes = FieldParticles.Make(transform, "Motes", moteMaterial, gravity: 0f);
            _light = new GameObject("Light").AddComponent<Light>();
            _light.transform.SetParent(transform, false);
            _light.type = LightType.Point;
            _light.color = LightColor;
            _light.shadows = LightShadows.None;
        }

        private void Update()
        {
            if (!IsSpawned) return;
            float dt = Time.deltaTime;
            _age += dt;
            if (IsServer) ServerMove(dt);

            float shown = _ending.Value ? Random.Range(0.15f, 1f) : 1f;
            if (_bubble != null)
            {
                _bubble.localScale = Vector3.one * (Radius * 2f);
                _block.SetFloat(FadeId, shown);
                _shown.SetPropertyBlock(_block);
            }
            _light.range = Radius * 2.5f;
            _light.intensity = glow * shown;

            if (_motes == null || _ending.Value) return;
            _moteDue += motesPerSecond * dt;
            for (; _moteDue >= 1f; _moteDue -= 1f)
                FieldParticles.Emit(_motes, transform.position + Random.insideUnitSphere * (Radius * 0.85f), Vector3.up * Random.Range(0.6f, 1.6f),
                                    Random.Range(0.6f, 1.2f), Random.Range(0.03f, 0.08f));
        }

        public override void OnNetworkDespawn()
        {
            if (_ending.Value && burst != null) FxPool.Play(burst, transform.position, Quaternion.identity, life: BurstLife);   // not as the game shuts down
        }
    }
}
