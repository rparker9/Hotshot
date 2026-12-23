using System;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// A projectile that shatters into shards at the first thing it hits (ProjectileShot.refract; the Prismatic Lancer). Off a
    /// wall, the ground or a prop the shards fan out round its bounce; off a body they fan out behind it. Each shard then
    /// bounces on, straight through any body it hurts. Flown by ProjectileSystem on every machine; the fan is drawn from the
    /// shot's direction, not rolled, so every machine gets the same one.
    /// </summary>
    [Serializable]
    public sealed class RefractSettings
    {
        [Tooltip("How many shards it breaks into at its first hit. Higher = denser crossfire; 0 = off, it just lands.")]
        [Range(0, 8)] public int shards = 0;
        [Tooltip("How far the shards fan out. Higher = more scattered; lower = they stay near the bounce, easier to bank.")]
        [Unit("°")][Range(0f, 80f)] public float spread = 35f;
        [Tooltip("How many more times each shard bounces (or goes through a body) before it's done. Higher = rooms fill up more.")]
        [Range(0, 8)] public int bounces = 3;
        [Tooltip("What each shard's hit does, before hitbox multipliers. The bolt's own hit does the weapon's Damage. Shards " +
                 "do no On Impact effects, so they never stagger.")]
        [Min(0f)] public float shardDamage = 6f;
        [Tooltip("How fast shards fly. Lower = easier to see bouncing.")]
        [Unit("m/s")][Min(1f)] public float shardSpeed = 120f;
        [Tooltip("How far each shard flies in all, bounces included.")]
        [Unit("m")][Min(1f)] public float shardRange = 60f;

        public bool On => shards > 0;

        /// <summary>One shard's direction: fanned evenly round the axis, each a bit off. Shot: the direction it was fired in,
        /// which every machine knows exactly.</summary>
        internal Vector3 Fan(Vector3 axis, Vector3 shot, int index)
        {
            float round = (index + ShotDraw.From(shot, 20f + index) * 0.6f) / shards + ShotDraw.From(shot, 19f);
            float off = spread * Mathf.Lerp(0.4f, 1f, ShotDraw.From(shot, 40f + index));
            return Quaternion.LookRotation(axis) * (Quaternion.Euler(0f, 0f, round * 360f) * (Quaternion.Euler(off, 0f, 0f) * Vector3.forward));
        }
    }
}
