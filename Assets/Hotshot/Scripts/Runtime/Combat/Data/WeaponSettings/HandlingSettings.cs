using System;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>Bringing the gun up and aiming it (WeaponDefinition.handling): CharacterShooting blocks firing while
    /// it comes up, CharacterWeaponPose raises it, PlayerCamera zooms.</summary>
    [Serializable]
    public sealed class HandlingSettings
    {
        [Tooltip("Time to bring the gun up, and to put it away (a morph between forms is both). No firing or aiming meanwhile.")]
        [Unit("s")][Min(0f)] public float drawTime = 0.5f;
        [Tooltip("How long raising to aim takes (the pose and your zoom). No firing while it comes up.")]
        [Unit("s")][Min(0.01f)] public float adsTime = 0.18f;
        [Tooltip("Camera field of view while aiming, as a fraction of normal. Lower = more zoom (0.5 = 2× scope).")]
        [Range(0.3f, 1f)] public float adsFov = 0.8f;
    }
}
