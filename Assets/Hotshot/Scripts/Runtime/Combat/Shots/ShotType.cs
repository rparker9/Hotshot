using System;
using UnityEngine;

namespace Hotshot.Combat
{
    /// <summary>
    /// What one shot is (WeaponDefinition.shot, picked in the Inspector): Hitscan, Projectile, Wave, and later others.
    /// Each holds only its own settings and does its own four steps; CharacterShooting does everything around them
    /// (trigger, cadence, ammo, recoil, the network) and is the same for every type:
    ///
    ///   1. OwnerFire (owner, predicted): trace or spawn locally, show it at once, and fill the message.
    ///   2. ServerCheck (server): is the message well formed for this type? No = dropped, no round spent.
    ///      (Who sent it, the origin, fire rate and ammo are checked by CharacterShooting and ShotValidator.)
    ///   3. ServerFire (server, after the shot is accepted and its round spent): damage, pushes, cones, projectiles.
    ///   4. Present (everyone but the shooter, from the server's relay): show it.
    ///
    /// One instance per weapon asset, shared by everyone holding it: keep no per-shot state in fields.
    /// </summary>
    [Serializable]
    public abstract class ShotType
    {
        public abstract ShotPayload OwnerFire(WeaponDefinition def, IShooter shooter, Vector3 origin, Vector3 way);

        public abstract bool ServerCheck(WeaponDefinition def, ref ShotPayload shot);

        public abstract void ServerFire(WeaponDefinition def, IShooter shooter, ref ShotPayload shot);

        public abstract void Present(WeaponDefinition def, IShooter shooter, in ShotPayload shot);

        /// <summary>It goes by the shot's charge, and can go off in the shooter's hands (FiringSettings.overload).</summary>
        public virtual bool CanOverload => false;

        /// <summary>SERVER: held too long: it goes off in the shooter's hands instead of being fired. Its rounds are spent.</summary>
        public virtual void ServerOverload(WeaponDefinition def, IShooter shooter, in ShotPayload shot) { }

        /// <summary>Editor: warn about missing setup (WeaponDefinition.OnValidate calls it).</summary>
        public virtual void Validate(WeaponDefinition def) { }

        /// <summary>A real direction (about length 1): rejects zero, NaN and junk from a bad client.</summary>
        protected static bool IsDirection(Vector3 v) => v.sqrMagnitude > 0.5f && v.sqrMagnitude < 1.5f;
    }
}
