using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// The core's looks, on every machine: a black, writhing ball with a violet edge that flares with every lash, arcs spitting
    /// off it all the time, and a crack of dark lightning to whatever it throws. It shrinks to nothing as it collapses.
    /// </summary>
    public sealed partial class HavocCore
    {
        private const float Size = 0.35f;            // m: its radius
        private const float CollapseTime = 0.3f;     // s at the end
        private const float FlareTime = 0.15f;       // s
        private const float LashTime = 0.22f, SpitTime = 0.1f;       // s
        private const float LashWidth = 0.16f, SpitWidth = 0.05f;    // m
        private static readonly Color LightColor = new(0.55f, 0.15f, 1f);
        private static readonly int FlareId = Shader.PropertyToID("_Flare");

        [Header("Looks")]
        [Tooltip("The ball: a material with the Hotshot/Dark Core shader.")]
        [SerializeField] private Material coreMaterial;
        [Tooltip("Its lightning (Prefabs/FX_Arc Dark).")]
        [SerializeField] private ArcBolt arc;
        [Tooltip("Small arcs spitting off it, a second.")]
        [SerializeField, Min(0f)] private float spitPerSecond = 22f;
        [Tooltip("How bright its light gets with a lash.")]
        [SerializeField, Min(0f)] private float glow = 10f;

        private Transform _ball;
        private MeshRenderer _shown;
        private MaterialPropertyBlock _block;
        private Light _light;
        private float _flare, _collapse = 1f, _spitDue;

        [Rpc(SendTo.ClientsAndHost)]
        private void LashClientsRpc(ulong bodyId)
        {
            _flare = 1f;
            if (!NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(bodyId, out NetworkObject other) ||
                !other.TryGetComponent(out Elements body) || !body.enabled) return;   // gone since
            Vector3 from = transform.position, to = body.Surface(from);
            ArcBolt.Play(arc, from, to, LashWidth, LashTime);
            ArcBolt.Play(arc, from, to, LashWidth * 0.5f, LashTime);   // a second, thinner path beside it
        }

        private void BuildLooks()
        {
            if (arc == null)
                Debug.LogError($"[HavocCore] {name}: no Arc, so its lightning is invisible. Assign Prefabs/FX_Arc Dark on the prefab.", this);
            if (coreMaterial == null)
                Debug.LogError($"[HavocCore] {name}: no Core Material, so the ball is invisible. Assign Materials/Weapons/Dark Core on the prefab.", this);
            else
            {
                GameObject ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                ball.name = "Ball";
                DestroyImmediate(ball.GetComponent<Collider>());   // looks only: nothing may hit it, not even this step
                _ball = ball.transform;
                _ball.SetParent(transform, false);
                _shown = ball.GetComponent<MeshRenderer>();
                _shown.sharedMaterial = coreMaterial;
                _shown.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _block = new MaterialPropertyBlock();
            }
            _light = new GameObject("Light").AddComponent<Light>();
            _light.transform.SetParent(transform, false);
            _light.type = LightType.Point;
            _light.color = LightColor;
            _light.range = reach;
            _light.shadows = LightShadows.None;
        }

        private void Update()
        {
            if (!IsSpawned) return;
            float dt = Time.deltaTime;
            if (IsServer && !_ending.Value) ServerMove(dt);

            _flare = Mathf.MoveTowards(_flare, 0f, dt / FlareTime);
            if (_ending.Value) _collapse = Mathf.MoveTowards(_collapse, 0f, dt / CollapseTime);
            if (_ball != null)
            {
                _ball.localScale = Vector3.one * (Size * 2f * _collapse * (1f + 0.45f * _flare));
                _block.SetFloat(FlareId, _flare);
                _shown.SetPropertyBlock(_block);
            }
            _light.intensity = glow * _collapse * Mathf.Lerp(0.3f, 1f, _flare) * Random.Range(0.7f, 1f);

            _spitDue = Mathf.Min(_spitDue + spitPerSecond * _collapse * dt, 4f);
            for (; _spitDue >= 1f; _spitDue -= 1f)
            {
                Vector3 way = Random.onUnitSphere;
                ArcBolt.Play(arc, transform.position + way * (Size * 0.8f), transform.position + way * (Size + Random.Range(0.3f, 0.9f)),
                             SpitWidth, SpitTime, transform);
            }
        }
    }
}
