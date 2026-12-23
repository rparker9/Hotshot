using System;
using UnityEngine;
using Hotshot.Audio;

namespace Hotshot.Combat
{
    /// <summary>A gun's sounds (WeaponDefinition.sound; every machine, cosmetic and local only).</summary>
    [Serializable]
    public sealed class SoundSettings
    {
        [Tooltip("Played on every machine once per shot (not per pellet).")]
        public SoundDef fire;
        [Tooltip("Hums for as long as it fires, its pitch rising as the gun spins up. Use a clip that loops cleanly. Needs a " +
                 "gun model with Weapon Coils. Empty = none.")]
        public SoundDef loop;
        [Tooltip("Played where each bullet or projectile hits a surface.")]
        public SoundDef impact;
    }
}
