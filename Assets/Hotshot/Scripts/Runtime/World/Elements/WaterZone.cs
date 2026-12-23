using System.Collections.Generic;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// A box of water: whatever dips into it gets wet (Elements asks). Put it at the middle of the water's surface; the box
    /// goes down from there. It has no collider: nothing floats, and shots pass through. A generated level makes its own.
    /// </summary>
    public sealed class WaterZone : MonoBehaviour
    {
        [Tooltip("Width, depth (down from the surface) and length.")]
        [Unit("m")][SerializeField] private Vector3 size = new(10f, 2f, 10f);

        private static readonly List<WaterZone> Zones = new();

        public static bool Any => Zones.Count > 0;

        /// <summary>For water made in code.</summary>
        public void Configure(Vector3 newSize) => size = newSize;

        /// <summary>This point is at least this deep in some water.</summary>
        public static bool Covers(Vector3 point, float depth)
        {
            foreach (WaterZone zone in Zones)
            {
                Vector3 at = zone.transform.InverseTransformPoint(point);
                if (at.y <= -depth && at.y >= -zone.size.y && Mathf.Abs(at.x) <= zone.size.x * 0.5f && Mathf.Abs(at.z) <= zone.size.z * 0.5f)
                    return true;
            }
            return false;
        }

        private void OnEnable() => Zones.Add(this);

        private void OnDisable() => Zones.Remove(this);

        private void OnDrawGizmos()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            var middle = new Vector3(0f, -size.y * 0.5f, 0f);
            Gizmos.color = new Color(0.2f, 0.6f, 1f, 0.15f);
            Gizmos.DrawCube(middle, size);
            Gizmos.color = new Color(0.2f, 0.6f, 1f, 0.8f);
            Gizmos.DrawWireCube(middle, size);
        }

        // With domain reload off, statics survive between plays.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Zones.Clear();
    }
}
