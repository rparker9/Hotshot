using System;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>When a gun fires (WeaponDefinition.firing): how often, whether holding the trigger keeps firing, and
    /// whether each pull fires a burst. Works with every shot type: each round of a burst is a whole shot (ammo, damage,
    /// recoil, kick).
    /// The owner's cadence (CharacterShooting) and the server's fire-rate check (ShotValidator) both read it.</summary>
    [Serializable]
    public sealed class FiringSettings
    {
        [Tooltip("Hold the trigger to keep firing. Off = one shot per pull.")]
        public bool automatic = false;
        [Tooltip("Seconds between shots (at full speed, with Spin Up), or with a burst, from the start of one burst to the start of the next. " +
                 "Lower = faster. The server refuses shots that come faster than this allows.")]
        [Unit("s")][Min(0.01f)] public float interval = 0.25f;
        [Tooltip("Rounds each pull fires, Burst Interval apart; the burst finishes even if the trigger is let go. " +
                 "1 = no burst.")]
        [Min(1)] public int burstCount = 1;
        [Tooltip("Seconds between the rounds of a burst. Lower = the rounds bunch up tighter. Burst Count × this must " +
                 "fit inside Interval.")]
        [Unit("s")][Min(0.01f)] public float burstInterval = 0.07f;

        [Tooltip("How long you hold the trigger before it fires at full speed (Interval), like a minigun's barrel spinning up. " +
                 "It fires from the start, slower. 0 = full speed at once.")]
        [Unit("s")][Min(0f)] public float spinUp = 0f;
        [Tooltip("How long the barrel takes to stop from full speed once you let go. Fire again sooner and it carries on from " +
                 "there. Higher = easier to keep it going between bursts. Only with Spin Up.")]
        [Unit("s")][Min(0.01f)] public float windDown = 1.5f;
        [Tooltip("The rate of fire from a standstill, as a share of full speed. Lower = a slower start. Only with Spin Up.")]
        [Range(0.05f, 1f)] public float startRate = 0.35f;

        public bool SpinsUp => spinUp > 0f;

        /// <summary>Seconds between shots at this much spin (0 to 1; BarrelSpin).</summary>
        public float IntervalAt(float spin) => interval / RateAt(spin);

        /// <summary>The rate of fire at this much spin, as a share of full speed (Start Rate to 1; always 1 without Spin Up).</summary>
        public float RateAt(float spin) => SpinsUp ? Mathf.Lerp(startRate, 1f, spin) : 1f;

        private const float Slack = 0.12f;   // s: shots reach other machines unevenly

        /// <summary>How long after a shot the gun still counts as firing (s), for looks that last while the trigger is held
        /// (a stream, a hum): the trigger isn't synced, so every machine goes by the shots.</summary>
        /// <param name="spin">The barrel's spin at that shot: slower shots need longer.</param>
        public float Lasting(float spin) => IntervalAt(spin) + Slack;

        /// <summary>How long a burst lasts, first round to last (s).</summary>
        public float BurstSpan => (burstCount - 1) * burstInterval;
    }
}
