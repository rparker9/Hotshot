using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Where each hand goes while running. Each arm repeats one cycle: plant the hand ahead, hold it still
    /// while the body passes over, then swing it forward through the air. Every arm starts at a different
    /// point in the cycle, which is what makes it bound instead of scuttle.
    /// </summary>
    public sealed class ClaimantGait
    {
        private const float StandSpeed = 2f;   // m/s: slower than this, the hands stay planted

        private sealed class Step
        {
            public float Side, Forward, Offset;
            public bool Planted;
            public Vector3 Plant;                       // where the hand is planted (world)
            public Vector3 Lift = new(0f, -1f, -1f);    // where it left the ground, from the shoulder
        }

        private readonly Step[] _steps;

        /// <param name="shoulders">Where each arm starts, in the body's space.</param>
        public ClaimantGait(Vector3[] shoulders)
        {
            _steps = new Step[shoulders.Length];
            for (int i = 0; i < shoulders.Length; i++)
            {
                Vector3 s = shoulders[i];
                bool middle = Mathf.Abs(s.x) < 0.01f;
                float side = middle ? -0.4f : Mathf.Sign(s.x);

                // Front arms land together, back arms half a cycle later, left and right slightly apart.
                float offset = s.z > 0.1f ? 0f : s.z < -0.1f ? 0.46f : 0.24f;
                offset += side * 0.045f + (middle ? 0.6f : 0f);
                _steps[i] = new Step { Side = side, Forward = s.z, Offset = offset };
            }
        }

        /// <summary>Back on the ground: forget where the hands were planted before.</summary>
        public void Restart()
        {
            foreach (Step step in _steps) step.Planted = false;
        }

        public void Move(int index, ClaimantArm arm, ClaimantMotor motor, float cadence, float phase)
        {
            Step step = _steps[index];
            Vector3 shoulder = arm.Root;
            Vector3 forward = motor.Facing * Vector3.forward;
            Vector3 right = motor.Facing * Vector3.right;
            float speed = motor.Velocity.magnitude;
            bool standing = speed < StandSpeed;

            // The share of the cycle the hand is down. Faster = shorter, or the arm couldn't reach.
            float reach = arm.Length * 0.82f;
            float down = standing ? 1f : Mathf.Clamp(1.5f * reach * cadence / speed, 0.12f, 0.55f);

            // Land this far ahead: front arms reach out, back arms push off behind.
            float ahead = standing
                ? step.Forward * 2f
                : speed * down / cadence * (step.Forward > 0.1f ? 0.68f : 0.4f);
            Vector3 landing = motor.Ground(shoulder + forward * ahead + right * (step.Side * reach * 0.3f));

            float cycle = Mathf.Repeat(phase - step.Offset, 1f);
            if (cycle < down)
            {
                bool tooFar = standing && Vector3.Distance(step.Plant, shoulder) > arm.Length * 1.05f;
                if (!step.Planted || tooFar) step.Plant = landing;
                step.Planted = true;

                if (standing) arm.ReachFor(step.Plant, 18f);
                else arm.Place(step.Plant);
                step.Lift = arm.Hand - shoulder;
                return;
            }

            // In the air: hang behind for a moment, then whip forward.
            step.Planted = false;
            float air = (cycle - down) / (1f - down);
            float swing = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.28f, 0.97f, air));
            float arc = Mathf.Max(0f, Mathf.Sin(Mathf.PI * air));

            Vector3 hand = Vector3.Lerp(step.Lift, landing - shoulder, swing);
            hand += Vector3.up * (Mathf.Pow(arc, 1.4f) * (0.55f + 0.2f * arm.Length));
            hand += right * (step.Side * arc * 0.25f);
            arm.Place(shoulder + hand);
        }
    }
}