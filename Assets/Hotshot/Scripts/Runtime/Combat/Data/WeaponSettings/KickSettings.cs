using System;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// The held gun's kick on each shot (WeaponDefinition.kick; WeaponKick springs, CharacterWeaponPose places the
    /// gun, every body). Looks only: separate from Recoil, which kicks your aim. Each number is where one shot alone
    /// peaks; quick shots add up.
    /// </summary>
    [Serializable]
    public sealed class KickSettings
    {
        [Tooltip("How far one shot tips the held gun up, at its peak, before it springs back (scaled hip to aiming in " +
                 "CharacterWeaponPose). Seen by everyone, looks only: separate from Recoil, which kicks your aim. " +
                 "Quick shots add up.")]
        [Unit("°")] public float pitch = 4f;
        [Tooltip("How far one shot turns the held gun left or right, up to this much either way, at its peak. On your own " +
                 "screen it goes the same way as Recoil Yaw; others roll their own. 0 = straight up.")]
        [Unit("°")][Min(0f)] public float yaw = 0f;
        [Tooltip("How far one shot twists the held gun around the barrel, random either way, at its peak. A little " +
                 "makes it look held, not bolted on. 0 = none.")]
        [Unit("°")][Min(0f)] public float roll = 0f;
        [Tooltip("How far one shot pushes the held gun back toward the shooter, at its peak. It springs back faster " +
                 "than the gun tips (CharacterWeaponPose's Back Speed-up), so it hits the shoulder before the muzzle rises.")]
        [Unit("m")][Min(0f)] public float back = 0.03f;
        [Tooltip("How fast the kick snaps back to rest. Higher = crisper and lighter; lower = slower and heavier.")]
        [Unit("Hz")][Range(0.5f, 20f)] public float frequency = 6f;
        [Tooltip("How much it rebounds as it settles. 1 = straight back, no rebound; lower = it swings past rest and " +
                 "back, more the lower it goes.")]
        [Range(0.1f, 1f)] public float damping = 0.45f;
        [Tooltip("How far the held gun trembles, steadily, for as long as it fires (a stream, not separate shots). Builds up with the rate of fire on a gun with Spin Up. On top " +
                 "of the kick, which can be 0. Scaled hip to aiming like the kick. 0 = none.")]
        [Unit("°")][Min(0f)] public float tremble = 0f;
    }
}
