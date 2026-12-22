using System;
using UnityEngine;
using Random = UnityEngine.Random;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// A shot made of pellets (rays or projectiles), spread around the aim, each shoving what it hits: the part
    /// HitscanShot and ProjectileShot share.
    /// </summary>
    [Serializable]
    public abstract class PelletShot : ShotType
    {
        [Tooltip("Rays or projectiles per trigger pull (shotgun > 1). The server refuses more.")]
        [Min(1)] public int pellets = 1;
        [Tooltip("Half-angle of the spread cone, aimed down sights")]
        [Unit("°")][Min(0f)] public float spreadDegrees = 0.5f;
        [Tooltip("Spread when firing from the hip, as a multiple of Spread Degrees (a shotgun may want less, a rifle more)")]
        [Min(1f)] public float hipSpreadMultiplier = 2.5f;

        [Tooltip("Shove on props and vehicles it hits, per pellet, in N·s. " +
                 "Speed change = impulse / mass: 4 moves a 2 kg crate 2 m/s, a 450 kg wagon about 1 cm/s. " +
                 "Characters take Character Impulse instead; explosions use the Blast speeds.")]
        [Unit("N·s")][Min(0f)] public float impactImpulse = 4f;
        [Tooltip("Stopping power: the shove on a character, per pellet, in N·s, falling off with range like " +
                 "damage. A character is about 70 kg: 70 N·s is 1 m/s, a stagger; 280 N·s at once (4 m/s) knocks them " +
                 "down (Knock Over Speed). Hits to the legs count more toward a knockdown, arms and head less.")]
        [Unit("N·s")][Min(0f)] public float characterImpulse = 20f;

        /// <summary>One pellet's direction: the aim, spread inside the cone (tighter aimed down sights).</summary>
        protected Vector3 Spread(Vector3 way, bool aiming)
        {
            float spread = spreadDegrees * (aiming ? 1f : hipSpreadMultiplier);
            if (spread <= 0f) return way;
            Vector2 r = Random.insideUnitCircle * Mathf.Tan(Mathf.Min(spread, 60f) * Mathf.Deg2Rad);
            return (Quaternion.LookRotation(way) * new Vector3(r.x, r.y, 1f)).normalized;
        }

        /// <summary>A claim of this many pellets is allowed.</summary>
        protected bool PelletCountOk(int count) => count >= 1 && count <= pellets;
    }
}
