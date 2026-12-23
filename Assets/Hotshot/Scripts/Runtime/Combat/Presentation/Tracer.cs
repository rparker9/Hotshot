using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// Minimal bullet tracer: a two-point LineRenderer from the FxPool. Length 0 = the whole line from gun to hit, for
    /// Duration. More = a short streak that flies there at Speed (the Minigun's); position 0 is its front. Only looks:
    /// the hit has already happened.
    /// </summary>
    [RequireComponent(typeof(LineRenderer))]
    public sealed class Tracer : MonoBehaviour
    {
        [Tooltip("How long the line shows (s). Not used by a flying streak (Length above 0).")]
        [Unit("s")] [SerializeField, Min(0.01f)] private float duration = 0.05f;
        [Tooltip("0 = the whole line at once. More = a streak this long flies from the gun to the hit; higher = longer.")]
        [Unit("m")] [SerializeField, Min(0f)] private float length = 0f;
        [Tooltip("How fast the streak flies (Length above 0). Higher = quicker; too fast for its Length and it looks like dashes.")]
        [Unit("m/s")] [SerializeField, Min(1f)] private float speed = 400f;

        private static readonly int SeedId = Shader.PropertyToID("_Seed");

        private LineRenderer _line;
        private MaterialPropertyBlock _block;
        private Vector3 _from, _way;
        private float _distance, _born;
        private bool _flying;

        public void Init(Vector3 from, Vector3 to)
        {
            if (_line == null) _line = GetComponent<LineRenderer>();
            _line.useWorldSpace = true;
            _line.positionCount = 2;
            _flying = length > 0f;
            if (_flying)
            {
                Fly(from, to);
                return;
            }
            _line.SetPosition(0, from);
            _line.SetPosition(1, to);
            FxPool.ReleaseAfter(gameObject, duration);   // not from the pool (placed by hand): destroyed then
        }

        private void Fly(Vector3 from, Vector3 to)
        {
            _from = from;
            _distance = Vector3.Distance(from, to);
            _way = _distance > 0f ? (to - from) / _distance : Vector3.forward;
            _born = Time.time;

            _block ??= new MaterialPropertyBlock();
            _block.SetFloat(SeedId, Random.value * 50f);   // Hotshot/Plasma Streak: no two look the same
            _line.SetPropertyBlock(_block);

            Show();
            FxPool.ReleaseAfter(gameObject, Mathf.Max(0.01f, _distance / speed));   // its tail has arrived
        }

        private void LateUpdate()
        {
            if (_flying) Show();
        }

        /// <summary>Whole from the first frame, so a point-blank shot still shows; it shortens into the hit.</summary>
        private void Show()
        {
            float tail = Mathf.Min((Time.time - _born) * speed, _distance);
            float front = Mathf.Min(tail + length, _distance);
            _line.SetPosition(0, _from + _way * front);
            _line.SetPosition(1, _from + _way * tail);
        }
    }
}
