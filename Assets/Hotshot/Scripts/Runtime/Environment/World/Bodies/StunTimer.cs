using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// SERVER: how long a body is still stunned (IWorldBody.ServerStun). Stuns don't add up: the one that ends last
    /// counts. So an arc stuns once, and a field keeps renewing a short one on whatever is inside it.
    /// </summary>
    public struct StunTimer
    {
        private float _until;   // Time.time

        public bool IsOn => Time.time < _until;

        /// <summary>Seconds left. 0: not stunned.</summary>
        public float Left => Mathf.Max(0f, _until - Time.time);

        public void Stun(float seconds) => _until = Mathf.Max(_until, Time.time + seconds);

        public void Clear() => _until = 0f;
    }
}
