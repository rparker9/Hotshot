using System;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>How much a shot hurts and how far it reaches (WeaponDefinition.damage). Hitboxes multiply it.</summary>
    [Serializable]
    public sealed class DamageSettings
    {
        [Tooltip("Damage per pellet, projectile or wave, before hitbox multipliers and falloff.")]
        [Min(0f)] public float amount = 25f;
        [Tooltip("Hitscan max distance; also how far aiming looks")]
        [Unit("m")][Min(0.1f)] public float range = 100f;
        [Tooltip("Hitscan only. X = distance / range (0..1), Y = damage multiplier")]
        public AnimationCurve falloff = AnimationCurve.Constant(0f, 1f, 1f);

        /// <summary>Damage at this distance (m), after falloff, before hitbox multipliers.</summary>
        public float At(float distance) => amount * falloff.Evaluate(Mathf.Clamp01(distance / range));
    }
}
