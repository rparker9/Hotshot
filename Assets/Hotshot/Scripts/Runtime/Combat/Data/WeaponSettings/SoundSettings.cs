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
        [Tooltip("Played where each bullet or projectile hits a surface.")]
        public SoundDef impact;
    }
}
