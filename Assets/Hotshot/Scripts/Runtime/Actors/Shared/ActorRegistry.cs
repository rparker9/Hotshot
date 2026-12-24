using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.Actors
{
    /// <summary>
    /// Every spawned actor, on every machine, so nothing has to search the scene for them. Each adds itself when it spawns
    /// and removes itself when it despawns.
    /// </summary>
    public static class ActorRegistry
    {
        private static readonly List<IActor> _all = new();

        /// <summary>Every spawned actor, dead ones that are still lying about included. Don't spawn or despawn one while
        /// looping over it.</summary>
        public static IReadOnlyList<IActor> All => _all;

        public static void Add(IActor actor)
        {
            if (!_all.Contains(actor)) _all.Add(actor);
        }

        public static void Remove(IActor actor) => _all.Remove(actor);

        // With domain reload off, statics survive between plays.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _all.Clear();
    }
}
