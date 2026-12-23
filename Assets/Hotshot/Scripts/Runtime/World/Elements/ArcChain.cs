using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// SERVER: which bodies an arc jumps through. From each to the nearest it hasn't been to, with nothing solid between;
    /// metal and wet things are reached from further off and count as nearer (ElementSettings).
    /// </summary>
    public static class ArcChain
    {
        private const float BodySize = 4f;   // m a body can reach out from its middle (the truck): widens the search only

        private static Collider[] _overlap = new Collider[128];
        private static RaycastHit[] _between = new RaycastHit[32];
        private static readonly HashSet<Elements> Tried = new();

        /// <summary>First, and up to this many more, in the order the arc goes. The list is yours.</summary>
        public static List<Elements> From(Elements first, int jumps)
        {
            var chain = new List<Elements> { first };
            for (int i = 0; i < jumps; i++)
            {
                Elements next = Next(chain);
                if (next == null) break;
                chain.Add(next);
            }
            return chain;
        }

        private static Elements Next(List<Elements> chain)
        {
            Elements source = chain[^1];
            ElementSettings settings = source.Settings;
            Vector3 middle = source.Center;
            float search = Mathf.Max(settings.arcReach, settings.conductorReach) + BodySize;
            int count;
            while ((count = Physics.OverlapSphereNonAlloc(middle, search, _overlap, ~0, QueryTriggerInteraction.Ignore)) == _overlap.Length)
                _overlap = new Collider[_overlap.Length * 2];   // full: there may be more

            Tried.Clear();
            Elements best = null;
            float nearest = 1f;   // as a share of its reach: 1 is as far as it goes
            for (int i = 0; i < count; i++)
            {
                Elements other = Elements.Of(_overlap[i]);
                if (other == null || !Tried.Add(other) || other.IsInside || chain.Contains(other)) continue;
                Vector3 to = other.Surface(middle);
                float share = Vector3.Distance(source.Surface(to), to) / (other.Conducts ? settings.conductorReach : settings.arcReach);
                if (share >= nearest || Blocked(middle, other.Center)) continue;
                nearest = share;
                best = other;
            }
            return best;
        }

        /// <summary>The ground or a wall is between. Bodies don't block it.</summary>
        private static bool Blocked(Vector3 from, Vector3 to)
        {
            Vector3 way = to - from;
            float length = way.magnitude;
            if (length < 0.01f) return false;
            int count;
            while ((count = Physics.RaycastNonAlloc(from, way / length, _between, length, ~0, QueryTriggerInteraction.Ignore)) == _between.Length)
                _between = new RaycastHit[_between.Length * 2];
            for (int i = 0; i < count; i++)
                if (WorldBodies.Of(_between[i].collider) == null) return true;
            return false;
        }
    }
}
