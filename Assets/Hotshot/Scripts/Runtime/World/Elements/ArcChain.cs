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
        private static readonly List<Elements> Around = new();

        /// <summary>First, and up to this many more, in the order the arc goes. The list is yours.</summary>
        /// <param name="never">It doesn't go to this one, or null.</param>
        public static List<Elements> From(Elements first, int jumps, Elements never = null)
        {
            var chain = new List<Elements> { first };
            for (int i = 0; i < jumps; i++)
            {
                Elements next = Next(chain, never);
                if (next == null) break;
                chain.Add(next);
            }
            return chain;
        }

        private static Elements Next(List<Elements> chain, Elements never)
        {
            Elements source = chain[^1];
            ElementSettings settings = source.Settings;
            Vector3 middle = source.Center;
            Elements.Near(middle, Mathf.Max(settings.arcReach, settings.conductorReach) + Elements.SearchMargin, Around);

            Elements best = null;
            float nearest = 1f;   // as a share of its reach: 1 is as far as it goes
            foreach (Elements other in Around)
            {
                if (other == never || chain.Contains(other)) continue;
                Vector3 to = other.Surface(middle);
                float share = Vector3.Distance(source.Surface(to), to) / (other.Conducts ? settings.conductorReach : settings.arcReach);
                if (share >= nearest || Elements.Blocked(middle, other.Center)) continue;
                nearest = share;
                best = other;
            }
            return best;
        }
    }
}
