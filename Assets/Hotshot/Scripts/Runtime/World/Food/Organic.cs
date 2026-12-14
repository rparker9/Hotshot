using System.Collections.Generic;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// Food: anything a claimant can eat carries one. How much it's worth (biomass), how far off it can be sensed, and
    /// where it is (for a ragdoll, the part that actually moves).
    ///
    /// Every enabled one is in All, on every machine; only the server's claimants read it. Nothing here eats or is
    /// eaten yet: that's the next step (grab, bind, absorb).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Organic : MonoBehaviour
    {
        private static readonly List<Organic> _all = new();

        [Tooltip("How much it's worth eating. A body is about 20; the cursed cargo will be far more.")]
        [Min(0.1f)][SerializeField] private float biomass = 20f;
        [Tooltip("How far off a claimant can sense it. Strong food carries further.")]
        [Unit("m")][Min(1f)][SerializeField] private float senseRange = 60f;
        [Tooltip("Where it is: the part that moves (a ragdoll's hips). Empty: this object.")]
        [SerializeField] private Transform center;

        /// <summary>Every enabled piece of food.</summary>
        public static IReadOnlyList<Organic> All => _all;

        public float Biomass => biomass;
        public float SenseRange => senseRange;
        /// <summary>The part that moves: what a claimant goes to.</summary>
        public Transform CenterTransform => center != null ? center : transform;
        public Vector3 Center => CenterTransform.position;

        private void OnEnable() => _all.Add(this);
        private void OnDisable() => _all.Remove(this);

        // With domain reload off, statics survive between plays.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _all.Clear();

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.5f, 0.8f, 0.2f);
            Gizmos.DrawWireSphere(Center, senseRange);
        }
    }
}
