using System;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// How much dust and grit a wave shot kicks up where its cone meets the ground or walls, and how it moves
    /// (WeaponDefinition.waveDust; ConcussionWave reads it each shot, so changes show on the next shot in Play mode).
    /// How it looks (colour, shading, lumps) is on the Wave Dust Material.
    /// </summary>
    [Serializable]
    public sealed class WaveDust
    {
        [Tooltip("How many puffs, next to the default. Lower = a thinner cloud with gaps; higher = thicker, and heavier to draw. 0 = no dust (grit still flies).")]
        [Range(0f, 3f)] public float density = 0.5f;
        [Tooltip("The smallest a puff starts (m across).")]
        [Unit("m")][Min(0.05f)] public float sizeMin = 0.3f;
        [Tooltip("The biggest a puff starts (m across).")]
        [Unit("m")][Min(0.05f)] public float sizeMax = 1.4f;
        [Tooltip("How many puffs are big. 0 = nearly all near Size Min, a few big; 1 = sizes spread evenly between Size Min and Size Max.")]
        [Range(0f, 1f)] public float bigPuffs = 0.3f;
        [Tooltip("How much a puff swells over its life (× its start size). Higher = the cloud spreads and fills its gaps.")]
        [Min(0.1f)] public float growth = 1.8f;
        [Tooltip("How long a puff hangs before it's gone (s). The big ones last up to a third longer.")]
        [Unit("s")][Min(0.1f)] public float lifetime = 1.4f;
        [Tooltip("How fast dust bursts out of a hit right in front of you (m/s); at the far end of the cone, a third of this. " +
                 "Drag brakes it, so higher throws it further, not for longer.")]
        [Unit("m/s")][Min(0f)] public float burstSpeed = 12f;
        [Tooltip("How hard the dust brakes. Higher = a short burst that stops and hangs; lower = it drifts on.")]
        [Min(0f)] public float drag = 4f;
        [Tooltip("How much grit (small dark specks, falling), next to the default. 0 = none.")]
        [Range(0f, 3f)] public float grit = 0.6f;
    }
}
