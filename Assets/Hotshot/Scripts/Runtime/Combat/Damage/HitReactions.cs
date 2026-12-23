using UnityEngine;
using Hotshot.Audio;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// EVERY MACHINE, cosmetic: what a hit looks like, shared by every weapon path (hitscan in HitscanShot,
    /// projectiles in ProjectileSystem). A body (IHitReactor) shows its own impact and flinches; anything else gets
    /// the weapon's world impact. A weapon with Impact On Bodies shows its impact on bodies too, with theirs (a
    /// plasma burst on flesh).
    /// </summary>
    public static class HitReactions
    {
        /// <summary>Damage that makes a flinch of strength 1.</summary>
        public const float DamagePerStrength = 30f;

        /// <summary>Longest an impact effect plays (s); one made of particles goes back to the pool as soon as they finish.</summary>
        private const float ImpactLife = 3f;

        /// <summary>How hard a hit of this much damage flinches a body.</summary>
        public static float Strength(float damage) => damage / DamagePerStrength;

        /// <summary>The body a hitbox belongs to, or null (a prop, a Health with no reactions).</summary>
        public static IHitReactor Of(Hitbox hitbox) =>
            hitbox != null && hitbox.Owner != null && hitbox.Owner.TryGetComponent(out IHitReactor body) ? body : null;

        /// <summary>
        /// The impact at a hit: the body's own if it has one, else the world one; with worldOnBodies, the world one as
        /// well (the body's sound only, so they don't stack). Returns true if it played a sound (callers cap how many
        /// one shot plays). On: what it hit, if known; a world impact on something that moves (a crate, the truck) moves
        /// with it, bullet hole and all.
        /// </summary>
        public static bool PlayImpact(IHitReactor body, GameObject worldPrefab, SoundDef worldSound, Vector3 point,
                                      Vector3 normal, bool withSound, bool worldOnBodies = false,
                                      Collider on = null)
        {
            SurfaceFx fx = body?.HitFx;
            GameObject prefab = fx != null ? fx.impactPrefab : worldPrefab;
            SoundDef sound = fx != null ? fx.impactSound : worldSound;

            Quaternion facing = Quaternion.LookRotation(normal);
            if (prefab != null)
            {
                GameObject shown = FxPool.Play(prefab, point, facing, life: ImpactLife);
                if (fx == null && on != null && on.attachedRigidbody != null) FxPool.Follow(shown, on.transform);
            }
            if (fx != null && worldOnBodies && worldPrefab != null && worldPrefab != prefab)
                FxPool.Play(worldPrefab, point, facing, life: ImpactLife);
            if (!withSound || sound == null) return false;
            AudioService.PlayAt(sound, point);
            return true;
        }
    }
}
