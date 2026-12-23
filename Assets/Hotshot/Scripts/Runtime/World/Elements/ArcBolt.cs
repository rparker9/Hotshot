using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// One bolt of lightning between two points: pooled, local, looks only. Two LineRenderers (Hotshot/Plasma Streak), one
    /// from each end, so both ends are hot; it takes a new crooked path several times in its short life. It can ride on
    /// something that moves (a gun, the truck). For lightning that stays on, see ArcStream.
    /// </summary>
    [DefaultExecutionOrder(120)]   // LateUpdate: after what it rides on has moved, before the pool (200)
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

        private readonly Vector3[] _points = new Vector3[MaxPoints];   // this frame's, in the world
        private Vector3[][] _paths;                                    // each line's, in the space of what it rides on
        private int _count;
        private MaterialPropertyBlock _block;
        private Transform _on;
        private Vector3 _from, _to;   // in the space of what it rides on (the world's, if nothing)
        private float _born, _life, _width, _jagDue;

        /// <summary>The material its lines are drawn with (ArcStream uses the same).</summary>
        public Material Material => lines.Length > 0 && lines[0] != null ? lines[0].sharedMaterial : null;

        /// <param name="on">Moves with this until it's gone. Null = stays where it is in the world.</param>
        public static void Play(ArcBolt prefab, Vector3 from, Vector3 to, float width, float life, Transform on = null)
        {
            if (prefab == null) return;   // ElementSettings' OnValidate says so
            FxPool.Play(prefab, from, Quaternion.identity, life: life).Begin(from, to, width, life, on);
        }

        private void Begin(Vector3 from, Vector3 to, float width, float life, Transform on)
        {
            _on = on;
            _from = on != null ? on.InverseTransformPoint(from) : from;
            _to = on != null ? on.InverseTransformPoint(to) : to;
            _width = width;
            _life = life;
            _born = Time.time;
            _jagDue = 0f;
            Show();
        }

        private void LateUpdate() => Show();

        private void Show()
        {
            if (_life <= 0f) return;   // not begun
            if (_on is not null && _on == null) return;   // what it rode on is gone: it holds still for its last moment

            float left = 1f - Mathf.Clamp01((Time.time - _born) / _life);
            bool jag = Time.time >= _jagDue;
            if (jag) _jagDue = Time.time + Rejag;

            _block ??= new MaterialPropertyBlock();
            _paths ??= new Vector3[lines.Length][];
            for (int i = 0; i < lines.Length; i++)
            {
                if (jag) Jag(_paths[i] ??= new Vector3[MaxPoints], backward: i % 2 == 1);
                if (jag || _on != null)
                {
                    for (int p = 0; p < _count; p++) _points[p] = _on != null ? _on.TransformPoint(_paths[i][p]) : _paths[i][p];
                    lines[i].positionCount = _count;
                    lines[i].SetPositions(_points);
                }
                lines[i].widthMultiplier = _width * Mathf.Lerp(0.4f, 1f, left);
                lines[i].GetPropertyBlock(_block);
                _block.SetFloat(FadeId, Mathf.Sqrt(left));
                if (jag) _block.SetFloat(SeedId, Random.value * 50f);
                lines[i].SetPropertyBlock(_block);
            }
        }

        private void Jag(Vector3[] path, bool backward)
        {
            // Worked out in the world, so its size doesn't depend on the scale of what it rides on.
            Vector3 from = _on != null ? _on.TransformPoint(_from) : _from;
            Vector3 along = (_on != null ? _on.TransformPoint(_to) : _to) - from;
            float length = along.magnitude;
            _count = Mathf.Clamp(Mathf.CeilToInt(length / kinkEvery) + 1, 4, MaxPoints);
            float stray = Mathf.Min(length * crooked, 0.5f);
            for (int i = 0; i < _count; i++)
            {
                float t = i / (_count - 1f);
                Vector3 off = i == 0 || i == _count - 1 ? Vector3.zero : Vector3.ProjectOnPlane(Random.insideUnitSphere, along) * stray;
                Vector3 point = from + along * t + off;
                path[backward ? _count - 1 - i : i] = _on != null ? _on.InverseTransformPoint(point) : point;
            }
        }
    }
}
