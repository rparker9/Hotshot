using UnityEngine;

namespace Hotshot.Combat
{
    /// <summary>
    /// A body that reacts to being hit: put it beside the Health of a character or creature (CharacterHitReaction,
    /// ClaimantMass). Looks only: bullets and projectiles flinch them and show their own impact, and each body
    /// decides what that looks like. Found through a hitbox's Health (HitReactions.Of). Being pushed is IWorldBody's.
    /// </summary>
    public interface IHitReactor
    {
        /// <summary>What a hit on this body looks and sounds like; null = the weapon's own (world) impact.</summary>
        SurfaceFx HitFx { get; }

        /// <summary>
        /// EVERY MACHINE, cosmetic: hit at point by a shot travelling along direction. Strength is about 1 for a
        /// 30-damage hit (HitReactions.Strength). Nothing here changes the game state.
        /// </summary>
        void Flinch(Vector3 point, Vector3 direction, float strength);
    }
}
