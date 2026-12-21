using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// SERVER: which bodies a field has already moved this physics step. Fields don't add up: two in one place (two zero-g
    /// fields, a gravity well inside a zero-g field) move each body once, whichever gets to it first.
    /// </summary>
    public static class FieldClaims
    {
        private static readonly HashSet<IWorldBody> Moved = new();
        private static float _step = -1f;

        /// <summary>True if no field has moved this body yet this physics step (and now this one has).</summary>
        public static bool Claim(IWorldBody body)
        {
            if (_step != Time.fixedTime)   // the first field this step
            {
                _step = Time.fixedTime;
                Moved.Clear();
            }
            return Moved.Add(body);
        }

        // With domain reload off, statics survive between plays.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Moved.Clear();
            _step = -1f;
        }
    }
}
