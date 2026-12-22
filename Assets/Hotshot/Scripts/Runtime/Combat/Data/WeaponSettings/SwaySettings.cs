using System;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>The held gun lagging behind how fast the aim turns (WeaponDefinition.sway; CharacterWeaponPose,
    /// every body). Looks only.</summary>
    [Serializable]
    public sealed class SwaySettings
    {
        [Tooltip("Degrees the gun lags per degree/second of turning. Higher = a heavier, looser gun.")]
        public float amount = 0.015f;
        [Tooltip("Most the gun lags, however fast you turn.")]
        [Unit("°")] public float max = 4f;
        [Tooltip("How quickly the gun catches up with the aim. Lower = it trails further behind (heavier).")]
        public float smoothing = 10f;
        [Tooltip("Sway while aiming, as a fraction of normal. Lower = steadier sights.")]
        [Range(0f, 1f)] public float adsSteadiness = 0.3f;
    }
}
