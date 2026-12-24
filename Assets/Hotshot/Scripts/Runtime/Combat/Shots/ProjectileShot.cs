using System;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// Projectiles, one per pellet, flown by ProjectileSystem as plain data. The shooter spawns a visible copy at once
    /// and sends each pellet's direction; the server flies its own invisible copies (the ones that hurt), fast-forwarded
    /// by half the shooter's round trip, and relays the directions so everyone else flies visible copies too. Where the
    /// server's copy lands: its Hit Damage, then its On Impact effects (a Blast, a Spawn On Impact...).
    /// </summary>
    [Serializable]
    public sealed class ProjectileShot : PelletShot
    {
        [Header("Flight")]
        [Unit("m/s")][Min(0.1f)] public float speed = 60f;
        [Tooltip("Multiplier on Physics.gravity. 0 = straight line")]
        public float gravityScale = 1f;
        [Tooltip("0 = raycast, > 0 = sphere cast")]
        [Unit("m")][Min(0f)] public float radius = 0.05f;
        [Tooltip("Seconds before a projectile that hits nothing is gone.")]
        [Unit("s")][Min(0.1f)] public float lifetime = 5f;
        [Tooltip("What it looks like in flight (pooled). Empty = invisible.")]
        public GameObject visual;

        [Tooltip("Homes on whatever is nearest the crosshair as it's fired, orbiting in; with nothing there it spirals off (the Hornet Drill). " +
                 "Turn Rate 0 = off: it flies straight. Needs Gravity Scale 0.")]
        public HomingSettings homing = new();

        [Header("Hit")]
        [Tooltip("It does the weapon's Damage to what it hits directly (with hitbox multipliers), and the body hit flinches. " +
                 "Off for shells whose Blast (On Impact) does the damage; on with a Blast as well, both hurt.")]
        public bool hitDamage = true;
        [Tooltip("Its direct hit doesn't hurt players, whatever the Player prefab's Damaged By Players says. What it does On Impact still " +
                 "happens to them (the Longinus pins teammates unharmed).")]
        public bool sparesPlayers = false;
        [Tooltip("Shatters at its first hit into shards that bounce on (the Prismatic Lancer). Shards 0 = off.")]
        public RefractSettings refract = new();

        public override ShotPayload OwnerFire(WeaponDefinition def, IShooter shooter, Vector3 origin, Vector3 way)
        {
            var dirs = new Vector3[pellets];
            Vector3 visualStart = shooter.MuzzlePosition;
            Hitbox target = homing.PickTarget(shooter, origin, way);
            for (int i = 0; i < dirs.Length; i++)
            {
                dirs[i] = Spread(way, shooter.IsAiming);
                ProjectileSystem.Instance.Spawn(def, this, origin, dirs[i], shooter.HitMask, shooter.Root, shooter.Vehicle,
                                                shooter.OwnerClientId, authoritative: false, catchUp: 0f, visualStart, target);
            }
            var shot = new ShotPayload { Origin = origin, Way = way, Directions = dirs };
            if (target != null)
            {
                shot.HasTarget = true;
                shot.Target = target.Owner.NetworkObject;
                shot.TargetPart = (byte)target.Index;
            }
            return shot;
        }

        public override bool ServerCheck(WeaponDefinition def, ref ShotPayload shot)
        {
            if (shot.Directions == null || !PelletCountOk(shot.Directions.Length)) return false;
            for (int i = 0; i < shot.Directions.Length; i++)
                if (!IsDirection(shot.Directions[i])) return false;   // not a real direction (also rejects NaN)
            return true;
        }

        public override void ServerFire(WeaponDefinition def, IShooter shooter, ref ShotPayload shot)
        {
            // The shooter's copy started half a round trip ago: skip ahead to match it.
            float catchUp = shooter.ServerCatchUp();
            Hitbox target = homing.FindTarget(shot, shooter);
            for (int i = 0; i < shot.Directions.Length; i++)
                ProjectileSystem.Instance.Spawn(def, this, shot.Origin, shot.Directions[i], shooter.HitMask, shooter.Root,
                                                shooter.Vehicle, shooter.OwnerClientId, authoritative: true, catchUp, shot.Origin, target);
            shot.CatchUp = catchUp;
        }

        public override void Present(WeaponDefinition def, IShooter shooter, in ShotPayload shot)
        {
            if (shot.Directions == null) return;
            float catchUp = shooter.CatchUpFrom(shot.CatchUp);
            Vector3 visualStart = shooter.MuzzlePosition;
            Hitbox target = homing.FindTarget(shot, shooter);
            for (int i = 0; i < shot.Directions.Length; i++)
                ProjectileSystem.Instance.Spawn(def, this, shot.Origin, shot.Directions[i], shooter.HitMask, shooter.Root,
                                                shooter.Vehicle, shooter.OwnerClientId, authoritative: false, catchUp, visualStart, target);
        }

        public override void Validate(WeaponDefinition def)
        {
            base.Validate(def);
            if (visual == null)
                Debug.LogWarning($"[WeaponDefinition] {def.name}: fires projectiles but has no Visual, so they're invisible.", def);
            if (homing.On && gravityScale != 0f)
                Debug.LogWarning($"[WeaponDefinition] {def.name}: its shot homes, so its Gravity Scale ({gravityScale}) bends the " +
                                 "orbits and spirals out of shape. Set it to 0.", def);
        }
    }
}
