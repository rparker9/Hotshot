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
        /// <summary>What the shooter is riding: the vehicle they sit in or stand on (its root), or null. Owner and SERVER.</summary>
        Transform Ride { get; }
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
        /// <summary>How fast the gun's barrel is spinning, 0 to 1 (always 1 for a gun without Spin Up).</summary>
        float Spin { get; }
        /// <summary>How long after its last shot the gun still counts as firing (s; FiringSettings.Lasting, at its spin now).</summary>
        float FiringLasts { get; }
        /// <summary>Where shots visually start on this machine: the muzzle you see.</summary>
        Vector3 MuzzlePosition { get; }
        /// <summary>The shooter's eye as this machine sees it (where a wave's look starts).</summary>
        Vector3 EyePosition { get; }
        /// <summary>Which way the shooter is aiming, as this machine sees it now (length 1), between shots too.</summary>
        Vector3 AimDirection { get; }

        /// <summary>SERVER: how far behind the shooter's own copy a projectile spawned now would be (s, capped).</summary>
        float ServerCatchUp();
        /// <summary>Others: how far to fast-forward a relayed projectile, given the server's catch-up (s, capped).</summary>
        float CatchUpFrom(float serverCatchUp);
    }
}
