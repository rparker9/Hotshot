using System;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>When a gun fires (WeaponDefinition.firing): how often, and whether holding the trigger keeps firing.
    /// The owner's cadence (CharacterShooting) and the server's fire-rate check (ShotValidator) both read it.</summary>
    [Serializable]
    public sealed class FiringSettings
    {
        [Tooltip("Hold the trigger to keep firing. Off = one shot per pull.")]
        public bool automatic = false;
        [Tooltip("Seconds between shots. Lower = faster. The server refuses shots that come faster than this.")]
        [Unit("s")][Min(0.01f)] public float interval = 0.25f;
    }
}
