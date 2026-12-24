using System.Collections.Generic;
using UnityEngine;
using Hotshot.Audio;

namespace Hotshot.World
{
    /// <summary>
    /// Optional: put on ground colliders to change how vehicle wheels behave, what marks and spray they leave, and how
    /// footsteps sound on them. No component = road (1, 1), the TireMarkSystem's default marks and the player's
    /// default footsteps.
    ///
    /// Suggested starting values:
    ///   Road / packed dirt   rolling 1     grip 1
    ///   Grass                rolling 2.5   grip 0.9
    ///   Gravel               rolling 3     grip 0.8
    ///   Mud                  rolling 8     grip 0.6   (heavy vehicle + mud = stuck)
    ///   Ice / wet stone      rolling 0.7   grip 0.25
    /// </summary>
    public sealed class GroundSurface : MonoBehaviour
    {
        [Tooltip("Multiplies each wheel's rolling resistance")]
        [SerializeField] private float rollingResistance = 1f;
        [Tooltip("Multiplies sideways grip and braking")]
        [SerializeField] private float grip = 1f;
        [Tooltip("Footsteps on this ground. Empty = the player's Default Footsteps.")]
        [SerializeField] private SoundDef footsteps;
        [Tooltip("Tyre marks and spray on this ground. Empty = the TireMarkSystem's Default Style (road).")]
        [SerializeField] private TireMarkStyle tireMarks;

        public float RollingResistance => rollingResistance;
        public float Grip => grip;
        public SoundDef Footsteps => footsteps;
        public TireMarkStyle TireMarks => tireMarks;

        /// <summary>Sets the feel from code, for ground that is generated rather than placed by hand.</summary>
        public void Configure(float rollingResistance, float grip)
        {
            this.rollingResistance = rollingResistance;
            this.grip = grip;
        }

        // Collider -> surface lookup, cached so wheels don't call GetComponent every physics step.
        private static readonly Dictionary<Collider, GroundSurface> Cache = new();

        public static GroundSurface For(Collider col)
        {
            if (col == null) return null;
            if (!Cache.TryGetValue(col, out var surface))
            {
                surface = col.GetComponentInParent<GroundSurface>();
                Cache[col] = surface; // caches "none" too
            }
            return surface;
        }

        private void OnDestroy() => Cache.Clear();
    }
}
