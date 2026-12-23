using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// One bolt of lightning between two points: pooled, local, looks only. Two LineRenderers (Hotshot/Plasma Streak), one
    /// from each end, so both ends are hot; it takes a new crooked path several times in its short life.
    /// </summary>
    public sealed class ArcBolt : MonoBehaviour
    {
        private const float Rejag = 0.045f;      // s between paths
        private const int MaxPoints = 24;

        private static readonly int FadeId = Shader.PropertyToID("_Fade");
        private static readonly int SeedId = Shader.PropertyToID("_Seed");

        [Tooltip("One from each end. Use World Space on.")]
        [SerializeField] private LineRenderer[] lines = new LineRenderer[0];
        [Tooltip("How crooked it is: how far each kink strays, as a share of the bolt's length. Higher = wilder.")]
        [SerializeField, Range(0f, 0.5f)] private float crooked = 0.12f;
        [Tooltip("How far apart the kinks are. Lower = finer zigzags.")]
        [Unit("m")][SerializeField, Min(0.02f)] private float kinkEvery = 0.35f;

        private readonly Vector3[] _points = new Vector3[MaxPoints];
        private MaterialPropertyBlock _block;
        private Vector3 _from, _to;
        private float _born, _life, _width, _jagDue;

        public static void Play(ArcBolt prefab, Vector3 from, Vector3 to, float width, float life)
        {
            if (prefab == null) return;   // ElementSettings' OnValidate says so
            FxPool.Play(prefab, from, Quaternion.identity, life: life).Begin(from, to, width, life);
        }

        private void Begin(Vector3 from, Vector3 to, float width, float life)
        {
            _from = from;
            _to = to;
            _width = width;
            _life = life;
            _born = Time.time;
            _jagDue = 0f;
            Show();
        }

        private void Update() => Show();

        private void Show()
        {
            if (_life <= 0f) return;   // not begun
            float left = 1f - Mathf.Clamp01((Time.time - _born) / _life);
            bool jag = Time.time >= _jagDue;
            if (jag) _jagDue = Time.time + Rejag;

            _block ??= new MaterialPropertyBlock();
            for (int i = 0; i < lines.Length; i++)
            {
                if (jag) Jag(lines[i], backward: i % 2 == 1);
                lines[i].widthMultiplier = _width * Mathf.Lerp(0.4f, 1f, left);
                lines[i].GetPropertyBlock(_block);
                _block.SetFloat(FadeId, Mathf.Sqrt(left));
                if (jag) _block.SetFloat(SeedId, Random.value * 50f);
                lines[i].SetPropertyBlock(_block);
            }
        }

        private void Jag(LineRenderer line, bool backward)
        {
            Vector3 along = _to - _from;
            float length = along.magnitude;
            int count = Mathf.Clamp(Mathf.CeilToInt(length / kinkEvery) + 1, 4, MaxPoints);
            float stray = Mathf.Min(length * crooked, 0.5f);
            for (int i = 0; i < count; i++)
            {
                float t = i / (count - 1f);
                Vector3 off = i == 0 || i == count - 1 ? Vector3.zero : Vector3.ProjectOnPlane(Random.insideUnitSphere, along) * stray;
                _points[backward ? count - 1 - i : i] = _from + along * t + off;
            }
            line.positionCount = count;
            line.SetPositions(_points);
        }
    }
}
