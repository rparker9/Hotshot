using UnityEngine;

namespace Hotshot.Characters
{
    /// <summary>
    /// Analytic two-bone IK on plain transforms (upper arm, forearm, hand), for use in LateUpdate after the
    /// Animator and Animation Rigging have run.
    ///
    /// The elbow is BUILT, not nudged: from the bone lengths and the shoulder-to-target distance (law of
    /// cosines), placed in the plane that contains the hint. So the result depends only on the target and the
    /// hint, never on how bent the animation happened to have the arm, and a straight arm can't flip its
    /// elbow from frame to frame.
    ///
    /// Optional shoulder assist: when the target is out of reach, the shoulder (clavicle) turns toward it,
    /// up to a limit, before the arm solves. Like reaching forward for a rifle's fore-end.
    /// </summary>
    public static class TwoBoneIK
    {
        private const float Epsilon = 1e-5f;

        /// <summary>
        /// Solve the arm. Returns how far the hand ended up from the target (0 = reached).
        /// </summary>
        /// <param name="shoulder">The clavicle, or null for no shoulder assist.</param>
        /// <param name="maxShoulderAngle">Most the clavicle may turn toward an out-of-reach target, degrees.</param>
        public static float Solve(Transform shoulder, Transform upper, Transform lower, Transform hand,
                                  Vector3 targetPos, Quaternion targetRot, Vector3 hint, float maxShoulderAngle = 0f)
        {
            float upperLen = Vector3.Distance(upper.position, lower.position);
            float lowerLen = Vector3.Distance(lower.position, hand.position);
            float reach = upperLen + lowerLen;

            if (shoulder != null && maxShoulderAngle > 0f)
                AssistShoulder(shoulder, upper, targetPos, reach, maxShoulderAngle);

            Vector3 a = upper.position;
            Vector3 toTarget = targetPos - a;
            float dist = toTarget.magnitude;
            if (dist < Epsilon || upperLen < Epsilon || lowerLen < Epsilon)
            {
                hand.rotation = targetRot;
                return Vector3.Distance(hand.position, targetPos);
            }
            Vector3 dir = toTarget / dist;

            // How far the hand can actually get (a hair short of straight, so the elbow keeps a plane).
            float d = Mathf.Clamp(dist, Mathf.Abs(upperLen - lowerLen) + Epsilon, reach * 0.999f);

            // Elbow angle at the shoulder, from the three side lengths.
            float cosA = Mathf.Clamp((upperLen * upperLen + d * d - lowerLen * lowerLen) / (2f * upperLen * d), -1f, 1f);
            float sinA = Mathf.Sqrt(1f - cosA * cosA);

            // Which way the elbow sticks out: toward the hint, across the shoulder-to-target line.
            Vector3 bend = Vector3.ProjectOnPlane(hint - a, dir);
            if (bend.sqrMagnitude < Epsilon) bend = Vector3.ProjectOnPlane(lower.position - a, dir);
            if (bend.sqrMagnitude < Epsilon) bend = Vector3.ProjectOnPlane(Vector3.down, dir);
            bend.Normalize();

            Vector3 elbow = a + dir * (upperLen * cosA) + bend * (upperLen * sinA);
            Vector3 wrist = a + dir * d;

            upper.rotation = Quaternion.FromToRotation(lower.position - a, elbow - a) * upper.rotation;
            lower.rotation = Quaternion.FromToRotation(hand.position - lower.position, wrist - lower.position) * lower.rotation;
            hand.rotation = targetRot;

            return Vector3.Distance(hand.position, targetPos);
        }

        /// <summary>Turn the clavicle toward the target by however much the arm is short, up to the limit.</summary>
        private static void AssistShoulder(Transform shoulder, Transform upper, Vector3 target, float reach, float maxAngle)
        {
            float short_ = Vector3.Distance(upper.position, target) - reach * 0.95f;
            if (short_ <= 0f) return;

            Vector3 pivot = shoulder.position;
            Vector3 toUpper = upper.position - pivot;
            Vector3 toTarget = target - pivot;
            if (toUpper.sqrMagnitude < Epsilon || toTarget.sqrMagnitude < Epsilon) return;

            // Turning by angle θ moves the upper arm about |toUpper|·θ: turn just enough, within the limit.
            float needed = short_ / toUpper.magnitude * Mathf.Rad2Deg;
            float angle = Mathf.Min(needed, maxAngle, Vector3.Angle(toUpper, toTarget));
            Vector3 axis = Vector3.Cross(toUpper, toTarget);
            if (axis.sqrMagnitude < Epsilon) return;

            shoulder.rotation = Quaternion.AngleAxis(angle, axis.normalized) * shoulder.rotation;
        }
    }
}
