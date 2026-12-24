using UnityEngine;

namespace Hotshot.Core
{
    /// <summary>
    /// A rotation in 4 bytes ("smallest three"), for pose messages. A unit quaternion's largest component can be rebuilt
    /// from the other three, which all lie within ±1/√2. So: 2 bits for which one was dropped, 10 bits for each of the
    /// others. About 0.1° of error.
    /// </summary>
    public static class PackedRotation
    {
        private const float QMin = -0.70710678f, QRange = 1.41421356f, QSteps = 1023f;

        public static uint Pack(Quaternion q)
        {
            q.Normalize();
            float ax = Mathf.Abs(q.x), ay = Mathf.Abs(q.y), az = Mathf.Abs(q.z), aw = Mathf.Abs(q.w);
            uint index = 0; float largest = ax, sign = q.x;
            if (ay > largest) { index = 1; largest = ay; sign = q.y; }
            if (az > largest) { index = 2; largest = az; sign = q.z; }
            if (aw > largest) { index = 3; sign = q.w; }
            if (sign < 0f) { q.x = -q.x; q.y = -q.y; q.z = -q.z; q.w = -q.w; }   // q and -q are the same turn

            float a, b, c;
            switch (index)
            {
                case 0: a = q.y; b = q.z; c = q.w; break;
                case 1: a = q.x; b = q.z; c = q.w; break;
                case 2: a = q.x; b = q.y; c = q.w; break;
                default: a = q.x; b = q.y; c = q.z; break;
            }
            return (index << 30) | (Quantize(a) << 20) | (Quantize(b) << 10) | Quantize(c);
        }

        public static Quaternion Unpack(uint packed)
        {
            uint index = packed >> 30;
            float a = Dequantize((packed >> 20) & 1023u);
            float b = Dequantize((packed >> 10) & 1023u);
            float c = Dequantize(packed & 1023u);
            float d = Mathf.Sqrt(Mathf.Max(0f, 1f - a * a - b * b - c * c));
            return index switch
            {
                0 => new Quaternion(d, a, b, c),
                1 => new Quaternion(a, d, b, c),
                2 => new Quaternion(a, b, d, c),
                _ => new Quaternion(a, b, c, d),
            };
        }

        private static uint Quantize(float v) => (uint)Mathf.Clamp(Mathf.RoundToInt((v - QMin) / QRange * QSteps), 0, 1023);
        private static float Dequantize(uint v) => v / QSteps * QRange + QMin;
    }
}
