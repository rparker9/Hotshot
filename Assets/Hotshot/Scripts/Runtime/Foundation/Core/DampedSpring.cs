using UnityEngine;

namespace Hotshot.Core
{
    /// <summary>
    /// A damped spring pulling a Vector3 back to zero, for kicks that snap out and settle (the held gun's kick, the
    /// camera's jolt). Tuned by Frequency (Hz: how fast it snaps home) and Damping (1 = no rebound; lower = it
    /// swings past zero and back, more the lower it goes).
    /// Kick takes how far one kick alone should reach at its peak, not a speed, so kicks are tuned in degrees or
    /// metres. Kicks add up. Steps in small fixed slices, so it behaves the same at any frame rate.
    /// </summary>
    public struct DampedSpring
    {
        private const float MaxSlice = 1f / 240f;
        private const float MaxFrame = 0.1f;   // a hitch longer than this is treated as this long
        private const float Rest = 1e-5f;

        public Vector3 Value;
        public Vector3 Velocity;

        public bool AtRest => Value == Vector3.zero && Velocity == Vector3.zero;

        /// <summary>Kick it: on its own (from rest), the spring would peak at this.</summary>
        public void Kick(Vector3 peak, float frequency, float damping) =>
            Velocity += peak / PeakPerSpeed(frequency, damping);

        public void Step(float dt, float frequency, float damping)
        {
            if (AtRest || dt <= 0f) return;

            float w = Omega(frequency);
            float z = Mathf.Clamp(damping, 0.05f, 1f);
            dt = Mathf.Min(dt, MaxFrame);
            int slices = Mathf.CeilToInt(dt / MaxSlice);
            float h = dt / slices;
            for (int i = 0; i < slices; i++)
            {
                Velocity += (-w * w * Value - 2f * z * w * Velocity) * h;   // semi-implicit Euler: stable at these steps
                Value += Velocity * h;
            }

            if (Value.sqrMagnitude < Rest * Rest && Velocity.sqrMagnitude < Rest * Rest)
                Reset();
        }

        /// <summary>Keep Value within this length; stops the part of Velocity still pushing it further out.</summary>
        public void Clamp(float maxLength)
        {
            float length = Value.magnitude;
            if (length <= maxLength || length < 1e-6f) return;
            Vector3 dir = Value / length;
            Value = dir * maxLength;
            float outward = Vector3.Dot(Velocity, dir);
            if (outward > 0f) Velocity -= dir * outward;
        }

        public void Reset()
        {
            Value = Vector3.zero;
            Velocity = Vector3.zero;
        }

        private static float Omega(float frequency) => 2f * Mathf.PI * Mathf.Max(frequency, 0.1f);

        /// <summary>How far the spring peaks per unit of speed given at rest (the exact solution, not the steps).</summary>
        private static float PeakPerSpeed(float frequency, float damping)
        {
            float w = Omega(frequency);
            float z = Mathf.Clamp(damping, 0.05f, 1f);
            if (z > 0.999f) return 1f / (w * 2.7182818f);   // critically damped: peaks at t = 1/w
            float s = Mathf.Sqrt(1f - z * z);
            return Mathf.Exp(-z / s * Mathf.Atan2(s, z)) / w;
        }
    }
}
