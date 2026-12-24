using UnityEngine;

namespace Hotshot.Combat
{
    /// <summary>
    /// SERVER: a shot's damage to what it ran into on the server itself (a projectile, a spear), and who it may hurt. Hitscan is told
    /// what it hit by the shooter and checks that first (HitscanShot); blasts and cones hurt everyone near once.
    /// </summary>
    public static class DirectHit
    {
        /// <summary>Hurts whoever this collider is part of, if it's anyone and the shot may.</summary>
        /// <param name="shot">Its Amount before the hitbox's multiplier. The Hitbox is filled in here.</param>
        /// <param name="sparesPlayers">It goes easy on people (Projectile Shot > Spares Players).</param>
        public static void ServerHurt(Collider hit, DamageInfo shot, bool sparesPlayers)
        {
            if (!hit.TryGetComponent(out Hitbox hitbox) || hitbox.Owner == null || !hitbox.Owner.DamagedByPlayers) return;
            if (sparesPlayers && hitbox.Owner.IsPlayer) return;
            shot.Amount *= hitbox.Multiplier;
            shot.Hitbox = hitbox;
            hitbox.Owner.ServerApplyDamage(shot);
        }
    }
}
