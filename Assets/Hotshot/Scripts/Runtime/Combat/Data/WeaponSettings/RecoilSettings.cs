using System;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>How each shot kicks the shooter's aim (WeaponDefinition.recoil; CharacterAim.AddRecoil, owner only).
    /// Moves where the next shot goes, so it's balance. Separate from Kick (the held gun) and Punch (the camera).</summary>
    [Serializable]
    public sealed class RecoilSettings
    {
        [Tooltip("How far each shot kicks your aim up. Moves where the next shot goes. Separate from Kick, which only " +
                 "moves the held gun.")]
        [Unit("°")] public float pitch = 1.5f;
        [Tooltip("Random left/right kick, up to this much either way. The held gun's Kick Yaw goes the same way.")]
        [Unit("°")] public float yaw = 0.5f;
        [Tooltip("How fast your aim settles back after each kick (per second). Lower = it hangs up there longer, so the " +
                 "gun feels heavier and quick follow-ups climb; higher = snaps straight back. 0 = never: the kick stays " +
                 "until you pull it down. Pulling the mouse against it counts as settling, so it never pulls past where " +
                 "you've aimed.")]
        [Unit("/s")][Min(0f)] public float returnSpeed = 12f;
    }
}
