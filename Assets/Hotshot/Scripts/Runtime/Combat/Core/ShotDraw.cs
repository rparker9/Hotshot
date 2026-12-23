using UnityEngine;

namespace Hotshot.Combat
{
    /// <summary>
    /// Chance that every machine agrees on without sending it: numbers drawn from a shot's direction, which is sent, so
    /// they vary from shot to shot but come out the same for every copy of one.
    /// </summary>
    internal static class ShotDraw
    {
        /// <summary>A number 0..1. Salt: a different one for each use.</summary>
        public static float From(Vector3 direction, float salt)
        {
            float mix = Mathf.Sin(Vector3.Dot(direction, new Vector3(129.898f, 782.33f, 377.19f)) + salt * 1.7f) * 437.585f;
            return mix - Mathf.Floor(mix);
        }
    }
}
