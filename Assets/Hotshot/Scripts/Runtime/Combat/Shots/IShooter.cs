using UnityEngine;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>
    /// What a shot type (ShotType) may ask of whoever fired it. CharacterShooting implements it; shot types live in
    /// Combat and can't see characters, so this is their only way to the shooter. Everything here works on every
    /// machine unless it says SERVER.
    /// </summary>
    public interface IShooter
    {
        /// <summary>The shooter's root: casts ignore it, and it's the attacker in DamageInfo.</summary>
        Transform Root { get; }
        /// <summary>The vehicle the shooter sits in (casts ignore it: the eye is inside), or null.</summary>
        Transform Vehicle { get; }
        /// <summary>The shooter's own body, which its cones skip, or null.</summary>
        IWorldBody Body { get; }
        /// <summary>What shots can hit: the world and the Hitbox layer.</summary>
        int HitMask { get; }
        /// <summary>Static world only: the server rejects hits claimed through these.</summary>
        LayerMask LineOfSightBlockers { get; }
        /// <summary>Allowed gap between a claimed hit point and the hitbox on the server (m).</summary>
        float HitTolerance { get; }
        /// <summary>Whose shot it is (damage credit).</summary>
        ulong OwnerClientId { get; }
        /// <summary>Aiming down sights (synced): spread is tighter.</summary>
        bool IsAiming { get; }
        /// <summary>Where shots visually start on this machine: the muzzle you see.</summary>
        Vector3 MuzzlePosition { get; }

        /// <summary>SERVER: how far behind the shooter's own copy a projectile spawned now would be (s, capped).</summary>
        float ServerCatchUp();
        /// <summary>Others: how far to fast-forward a relayed projectile, given the server's catch-up (s, capped).</summary>
        float CatchUpFrom(float serverCatchUp);

        /// <summary>Show hitscan results (tracers, impacts, flinches).</summary>
        void ShowHits(ShotHit[] hits);
        /// <summary>Show a wave going out this way (length 1), from the shooter's eye.</summary>
        void ShowWave(Vector3 way);
    }
}
