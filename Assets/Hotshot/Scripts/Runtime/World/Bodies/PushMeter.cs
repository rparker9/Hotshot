using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// SERVER: how hard something has been pushed lately, for a body that resists until it's too much (a standing
    /// character, a claimant holding on). Pushes add up and fade within about half a second, so one big shove and a steady
    /// pull both count, and a few bullets don't.
    /// </summary>
    public struct PushMeter
    {
        private const float Memory = 0.5f;   // s: a push has faded to about a third after this long

        private Vector3 _sum;
        private float _at;

        /// <summary>Add a push (m/s it would change the speed by). Returns what it has come to (m/s).</summary>
        public Vector3 Add(Vector3 velocityChange)
        {
            _sum = _sum * Mathf.Exp((_at - Time.time) / Memory) + velocityChange;
            _at = Time.time;
            return _sum;
        }

        public void Reset() => _sum = Vector3.zero;
    }
}
