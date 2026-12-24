using UnityEngine;

namespace Hotshot.Core
{
    /// <summary>
    /// Physics queries that never miss anything for lack of room. Unity's NonAlloc ones fill the array they're given and stop, in no
    /// particular order, so what's left out may be the nearest: these make the array bigger and look again. Triggers are ignored.
    ///
    /// Each returns how many it found, in no order. The array is the caller's own (a static field), not one shared by everyone: then a
    /// query made while going through another's results can't overwrite them.
    /// </summary>
    public static class PhysicsQuery
    {
        /// <param name="way">Length 1.</param>
        public static int Raycast(Vector3 from, Vector3 way, ref RaycastHit[] hits, float distance, int mask)
        {
            int count;
            while ((count = Physics.RaycastNonAlloc(from, way, hits, distance, mask, QueryTriggerInteraction.Ignore)) == hits.Length)
                hits = new RaycastHit[hits.Length * 2];   // full: there may be more
            return count;
        }

        /// <summary>What it starts inside of comes back with distance 0 and point (0,0,0).</summary>
        /// <param name="way">Length 1.</param>
        public static int SphereCast(Vector3 from, float radius, Vector3 way, ref RaycastHit[] hits, float distance, int mask)
        {
            int count;
            while ((count = Physics.SphereCastNonAlloc(from, radius, way, hits, distance, mask, QueryTriggerInteraction.Ignore)) == hits.Length)
                hits = new RaycastHit[hits.Length * 2];
            return count;
        }

        public static int OverlapSphere(Vector3 middle, float radius, ref Collider[] found, int mask)
        {
            int count;
            while ((count = Physics.OverlapSphereNonAlloc(middle, radius, found, mask, QueryTriggerInteraction.Ignore)) == found.Length)
                found = new Collider[found.Length * 2];
            return count;
        }

        public static int OverlapCapsule(Vector3 a, Vector3 b, float radius, ref Collider[] found, int mask)
        {
            int count;
            while ((count = Physics.OverlapCapsuleNonAlloc(a, b, radius, found, mask, QueryTriggerInteraction.Ignore)) == found.Length)
                found = new Collider[found.Length * 2];
            return count;
        }
    }
}
