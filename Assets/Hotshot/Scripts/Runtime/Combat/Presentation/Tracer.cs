using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>Minimal bullet tracer: a two-point LineRenderer, back to the FxPool after Duration.</summary>
    [RequireComponent(typeof(LineRenderer))]
    public sealed class Tracer : MonoBehaviour
    {
        [Tooltip("How long the line shows (s).")]
        [Unit("s")] [SerializeField, Min(0.01f)] private float duration = 0.05f;

        public void Init(Vector3 from, Vector3 to)
        {
            var line = GetComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.positionCount = 2;
            line.SetPosition(0, from);
            line.SetPosition(1, to);
            FxPool.ReleaseAfter(gameObject, duration);   // not from the pool (placed by hand): destroyed then
        }
    }
}
