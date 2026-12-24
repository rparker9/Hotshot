using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// SERVER: pushing something made of one or more Rigidbodies (a crate, a ragdoll).
    ///  - One Rigidbody: pushed at the point, so it also turns.
    ///  - Several, jointed: the push is shared so they all change speed alike, as one thing of their whole mass. A single
    ///    hit (Impulse) jerks the part it lands on first, up to MaxJerk: the whole of a blast on one forearm would tear
    ///    the joints apart.
    /// </summary>
    public static class JointedPush
    {
        private const float MaxJerk = 2f;   // m/s: most speed the part that's hit gets to itself

        public static void Push(IReadOnlyList<Rigidbody> bodies, Vector3 push, Vector3 point, ForceMode mode)
        {
            if (bodies.Count == 0) return;
            float mass = WorldBodies.MassOf(bodies);
            Vector3 impulse = WorldBodies.VelocityChange(push, mode, mass) * mass;   // N·s, whatever it came in as

            if (bodies.Count == 1)
            {
                if (!bodies[0].isKinematic) bodies[0].AddForceAtPosition(impulse, point, ForceMode.Impulse);
                return;
            }

            if (mode == ForceMode.Impulse)
            {
                Rigidbody hit = Nearest(bodies, point);
                Vector3 jerk = Vector3.ClampMagnitude(impulse, MaxJerk * hit.mass);
                if (!hit.isKinematic) hit.AddForce(jerk, ForceMode.Impulse);
                impulse -= jerk;
            }
            Vector3 shared = impulse / Mathf.Max(mass, 1e-3f);
            for (int i = 0; i < bodies.Count; i++)
                if (!bodies[i].isKinematic) bodies[i].AddForce(shared, ForceMode.VelocityChange);
        }

        /// <summary>Turn them all faster by this (world, rad/s), as one stiff thing, about their shared middle.</summary>
        public static void Spin(IReadOnlyList<Rigidbody> bodies, Vector3 change)
        {
            if (bodies.Count == 0) return;
            Vector3 middle = WorldBodies.CenterOf(bodies);
            for (int i = 0; i < bodies.Count; i++)
            {
                if (bodies[i].isKinematic) continue;
                bodies[i].AddForce(Vector3.Cross(change, bodies[i].worldCenterOfMass - middle), ForceMode.VelocityChange);
                bodies[i].AddTorque(change, ForceMode.VelocityChange);
            }
        }

        private static Rigidbody Nearest(IReadOnlyList<Rigidbody> bodies, Vector3 point)
        {
            Rigidbody nearest = bodies[0];
            float best = float.MaxValue;
            for (int i = 0; i < bodies.Count; i++)
            {
                float d = (bodies[i].worldCenterOfMass - point).sqrMagnitude;
                if (d >= best) continue;
                best = d;
                nearest = bodies[i];
            }
            return nearest;
        }
    }
}
