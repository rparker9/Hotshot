using System;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// Shoves what was hit, along the shot: props, claimants and the vehicle for their mass, characters as stopping
    /// power (IShotShove: flinch, stagger, knockdown). Per pellet. Through ImpactPhysics.
    /// </summary>
    [Serializable]
    public sealed class PushEffect : ImpactEffect
    {
        [Tooltip("Shove on props and vehicles it hits, per pellet, in N·s. " +
                 "Speed change = impulse / mass: 4 moves a 2 kg crate 2 m/s, a 450 kg wagon about 1 cm/s. " +
                 "Characters take Character Impulse instead.")]
        [Unit("N·s")][Min(0f)] public float impulse = 4f;
        [Tooltip("Stopping power: the shove on a character, per pellet, in N·s, falling off with range like " +
                 "damage (hitscan). A character is about 70 kg: 70 N·s is 1 m/s, a stagger; 280 N·s at once (4 m/s) knocks " +
                 "them down (Knock Over Speed). Hits to the legs count more toward a knockdown, arms and head less.")]
        [Unit("N·s")][Min(0f)] public float characterImpulse = 20f;

        public override void ServerApply(in Impact impact) =>
            ImpactPhysics.Push(impact.Collider, impact.Point, impact.Direction, impulse, characterImpulse * impact.Falloff);
    }
}
