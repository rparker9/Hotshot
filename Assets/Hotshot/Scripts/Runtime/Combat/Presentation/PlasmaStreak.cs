using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// A short streak of plasma on a LineRenderer (material: the Hotshot/Plasma Streak shader), pooled and local only.
    /// Two uses, picked by Life:
    ///   0 = a bolt's tail: trails behind (-Z) at a fixed length whatever the frame rate, growing out of the muzzle as
    ///       it flies so it never sticks out behind the gun. Lasts as long as the bolt.
    ///   more = a muzzle spear: points ahead (+Z), and thins and fades over its Life.
    /// </summary>
    [RequireComponent(typeof(LineRenderer))]
    public sealed class PlasmaStreak : MonoBehaviour
    {
        private static readonly int FadeId = Shader.PropertyToID("_Fade");
        private static readonly int SeedId = Shader.PropertyToID("_Seed");

        [Tooltip("How long the streak is (m). Higher = a longer tail or spear.")]
        [Unit("m")] [SerializeField, Min(0.01f)] private float length = 3f;
        [Tooltip("0 = a bolt's tail, behind it for as long as it flies. More = a muzzle spear, ahead of it, gone after " +
                 "this long; higher = it lingers.")]
        [Unit("s")] [SerializeField, Min(0f)] private float life = 0f;

        [Tooltip("Each time it plays, it turns up to this much either way round its parent's forward, so repeated shots don't " +
                 "look the same (the Minigun's prongs). Higher = more varied; 0 = always as placed. Only on a child of the effect.")]
        [Unit("°")] [SerializeField, Range(0f, 180f)] private float randomRoll = 0f;

        private LineRenderer _line;
        private MaterialPropertyBlock _block;
        private Vector3 _from;
        private Quaternion _placed;   // its rotation in the prefab
        private float _width, _born, _seed;

        private void Awake()
        {
            _line = GetComponent<LineRenderer>();
            _width = _line.widthMultiplier;
            _placed = transform.localRotation;
            _block = new MaterialPropertyBlock();
            _line.useWorldSpace = false;
            _line.positionCount = 2;
            _line.SetPosition(0, Vector3.zero);

            Material material = _line.sharedMaterial;
            if (material == null || !material.HasProperty(SeedId))
                Debug.LogError($"[PlasmaStreak] {name}: its LineRenderer needs a material with the Hotshot/Plasma Streak " +
                               "shader (Lancer Plasma).", this);
        }

        private void OnEnable()   // each time the pool plays it, already in place
        {
            _from = transform.position;
            _born = Time.time;
            _seed = Random.value * 50f;
            if (randomRoll > 0f)
                transform.localRotation = Quaternion.Euler(0f, 0f, Random.Range(-randomRoll, randomRoll)) * _placed;
            Show();
        }

        /// <summary>The bolt bounced here: its tail grows out of this point again, so it never sticks through the wall.</summary>
        public void StartFrom(Vector3 point) => _from = point;

        private void OnDisable()   // the bolt landed and only its trail is left
        {
            if (_line != null) _line.enabled = false;
        }

        private void LateUpdate() => Show();   // after the bolt has moved

        private void Show()
        {
            float reach = length, left = 1f;
            if (life > 0f) left = 1f - Mathf.Clamp01((Time.time - _born) / life);
            else reach = Mathf.Min(length, Vector3.Distance(_from, transform.position));

            _line.enabled = left > 0f && reach > 0.01f;
            if (!_line.enabled) return;

            _line.SetPosition(1, new Vector3(0f, 0f, life > 0f ? reach : -reach));
            _line.widthMultiplier = _width * Mathf.Lerp(0.4f, 1f, left);
            _line.GetPropertyBlock(_block);
            _block.SetFloat(FadeId, left);
            _block.SetFloat(SeedId, _seed);
            _line.SetPropertyBlock(_block);
        }
    }
}
