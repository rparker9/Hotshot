using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>What's in the way of something that flies by itself with no body of its own (a havoc core, a zero-g orb).</summary>
    public static class FieldSweep
    {
        private static RaycastHit[] _ahead = new RaycastHit[32];

        /// <summary>The ground, a wall or a ceiling in a ball's way. It goes through bodies, and out of what it's in already.</summary>
        /// <param name="way">Length 1.</param>
        public static bool World(Vector3 at, float radius, Vector3 way, float distance, out RaycastHit hit)
        {
            hit = default;
            int count = PhysicsQuery.SphereCast(at, radius, way, ref _ahead, distance, ~0);
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                if (_ahead[i].distance <= 0f || (found && _ahead[i].distance >= hit.distance)) continue;   // 0: it's in it already
                if (WorldBodies.Of(_ahead[i].collider) != null) continue;
                hit = _ahead[i];
                found = true;
            }
            return found;
        }

        /// <summary>The first ground straight below, through any bodies.</summary>
        public static bool Ground(Vector3 from, float reach, out Vector3 ground)
        {
            ground = from;
            int count = PhysicsQuery.Raycast(from, Vector3.down, ref _ahead, reach, ~0);
            float nearest = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                if (_ahead[i].distance >= nearest || WorldBodies.Of(_ahead[i].collider) != null) continue;
                nearest = _ahead[i].distance;
                ground = _ahead[i].point;
            }
            return nearest < float.MaxValue;
        }
    }
}
