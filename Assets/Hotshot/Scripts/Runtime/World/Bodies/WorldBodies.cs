using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.World
{
    /// <summary>Finding the IWorldBody a collider belongs to, and the sums every body shares.</summary>
    public static class WorldBodies
    {
        private static readonly HashSet<Rigidbody> Reported = new();

        /// <summary>
        /// The body this collider is part of, or null: the ground, a wall. Something loose without one is missing its
        /// PropBody, and says so once.
        /// </summary>
        public static IWorldBody Of(Collider collider)
        {
            if (collider == null) return null;
            IWorldBody body = collider.GetComponentInParent<IWorldBody>();
            if (body != null) return body;
            BodyLink link = collider.GetComponentInParent<BodyLink>();
            if (link != null) return link.Body;

            Rigidbody loose = collider.attachedRigidbody;
            if (loose != null && !loose.isKinematic && Reported.Add(loose))
                Debug.LogError($"[WorldBodies] {loose.transform.root.name}: '{loose.name}' has a Rigidbody but no IWorldBody, so " +
                               "shots and blasts can't push it. Add a PropBody beside its NetworkObject.", loose);
            return null;
        }

        /// <summary>What a push in any mode does to something of this mass, as a change of speed (m/s).</summary>
        public static Vector3 VelocityChange(Vector3 push, ForceMode mode, float mass)
        {
            switch (mode)
            {
                case ForceMode.Force: return push * (Time.fixedDeltaTime / Mathf.Max(mass, 1e-3f));
                case ForceMode.Impulse: return push / Mathf.Max(mass, 1e-3f);
                case ForceMode.Acceleration: return push * Time.fixedDeltaTime;
                default: return push;
            }
        }

        /// <summary>All of their mass (kg).</summary>
        public static float MassOf(IReadOnlyList<Rigidbody> bodies)
        {
            float mass = 0f;
            for (int i = 0; i < bodies.Count; i++) mass += bodies[i].mass;
            return mass;
        }

        // With domain reload off, statics survive between plays.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Reported.Clear();
    }
}
