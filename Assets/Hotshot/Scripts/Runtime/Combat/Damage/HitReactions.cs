using UnityEngine;
using Hotshot.Audio;

namespace Hotshot.Combat
{
    /// <summary>
    /// EVERY MACHINE, cosmetic: what a hit looks like, shared by every weapon path (hitscan in CharacterWeaponFx,
    /// projectiles in ProjectileSystem). A body (IHitReactor) shows its own impact and flinches; anything else gets
    /// the weapon's world impact.
    /// </summary>
    public static class HitReactions
    {
        /// <summary>Damage that makes a flinch of strength 1.</summary>
        public const float DamagePerStrength = 30f;

        /// <summary>How hard a hit of this much damage flinches a body.</summary>
        public static float Strength(float damage) => damage / DamagePerStrength;

        /// <summary>The body a hitbox belongs to, or null (a prop, a Health with no reactions).</summary>
        public static IHitReactor Of(Hitbox hitbox) =>
            hitbox != null && hitbox.Owner != null && hitbox.Owner.TryGetComponent(out IHitReactor body) ? body : null;

        /// <summary>
        /// The impact at a hit: the body's own if it has one, else the world one. Returns true if it played a sound
        /// (callers cap how many one shot plays).
        /// </summary>
        public static bool PlayImpact(IHitReactor body, GameObject worldPrefab, SoundDef worldSound, Vector3 point,
                                      Vector3 normal, bool withSound)
        {
            SurfaceFx fx = body?.HitFx;
            GameObject prefab = fx != null ? fx.impactPrefab : worldPrefab;
            SoundDef sound = fx != null ? fx.impactSound : worldSound;

            if (prefab != null)
                Object.Destroy(Object.Instantiate(prefab, point, Quaternion.LookRotation(normal)), 3f);
            if (!withSound || sound == null) return false;
            AudioService.PlayAt(sound, point);
            return true;
        }
    }
}
