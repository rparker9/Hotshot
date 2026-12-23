using System;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// The shooter's camera on each shot (WeaponDefinition.punch; PlayerCamera.Punch.cs, first person, own shots
    /// only).
    ///   - Punch: the view widens and shakes at once, then settles over Time.
    ///   - Jolt: a spring that snaps the view up and to the recoil's side, then back. Shots ignore it.
    ///   - Hum: a steady tremble for as long as it fires. Shots ignore it.
    /// </summary>
    [Serializable]
    public sealed class PunchSettings
    {
        [Tooltip("How much the shooter's view widens at once as it fires (°), settling over Time. 0 = none. " +
                 "Separate from recoil, which moves the aim.")]
        [Unit("°")][Min(0f)] public float fov = 0f;
        [Tooltip("How hard the shooter's view shakes as it fires (°), settling over Time. 0 = none.")]
        [Unit("°")][Min(0f)] public float shake = 0f;
        [Tooltip("How long the punch takes to settle (s). Shorter = snappier.")]
        [Unit("s")][Min(0.01f)] public float time = 0.2f;
        [Tooltip("How far one shot jolts the shooter's view up, at its peak, before it springs back: their head taking " +
                 "the shot. Doesn't move the aim (shots ignore it), unlike Recoil. Less when aiming (PlayerCamera's Jolt " +
                 "While Aiming). 0 = none.")]
        [Unit("°")][Min(0f)] public float joltPitch = 0f;
        [Tooltip("How far one shot jolts the view left or right, up to this much either way, the same way as Recoil Yaw. " +
                 "0 = none.")]
        [Unit("°")][Min(0f)] public float joltYaw = 0f;
        [Tooltip("How fast the jolt snaps back. Higher = a sharper tap; lower = a heavier shove.")]
        [Unit("Hz")][Range(0.5f, 20f)] public float joltFrequency = 8f;
        [Tooltip("How much the jolt rebounds as it settles. 1 = straight back; lower = it dips past rest and back.")]
        [Range(0.1f, 1f)] public float joltDamping = 0.5f;
        [Tooltip("How far the view trembles, steadily, for as long as it fires. Builds up with the rate of fire on a gun with Spin Up. Shots ignore it, like the jolt. Keep it tiny: " +
                 "over about 0.3 is hard to look at. 0 = none.")]
        [Unit("°")][Min(0f)] public float hum = 0f;
    }
}
