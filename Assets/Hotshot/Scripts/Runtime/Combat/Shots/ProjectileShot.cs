using System;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// Projectiles, one per pellet, flown by ProjectileSystem as plain data. The shooter spawns a visible copy at once
    /// and sends each pellet's direction; the server flies its own invisible copies (the ones that hurt), fast-forwarded
    /// by half the shooter's round trip, and relays the directions so everyone else flies visible copies too.
    /// </summary>
    [Serializable]
    public sealed class ProjectileShot : PelletShot
    {
        /// <summary>Blast speeds are written for something this heavy (kg): a person.</summary>
        private const float PersonMass = 70f;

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

        [Header("Explosion")]
        [Tooltip("> 0 makes impacts explode, with damage falling off linearly to the edge")]
        [Unit("m")][Min(0f)] public float explosionRadius = 0f;
        [Tooltip("How fast a person (70 kg) is thrown away from the centre (m/s), falling to 0 at the edge. " +
                 "Everything else gets the same push for its mass: lighter things fly faster, up to Max Blast Speed, the " +
                 "vehicle barely moves. Knocks characters down and tears claimants loose. 0 = nothing is thrown.")]
        [Unit("m/s")][Min(0f)] public float blastLaunchSpeed = 0f;
        [Tooltip("Extra upward speed for a person at the centre (m/s), falling off the same way, so the thrown fly up and out.")]
        [Unit("m/s")][Min(0f)] public float blastLift = 4f;
        [Tooltip("The fastest a blast throws anything (m/s), however light. Lower = crates fly less far.")]
        [Unit("m/s")][Min(0f)] public float maxBlastSpeed = 20f;

        [Header("Left behind")]
        [Tooltip("A networked prefab the server spawns where the projectile lands (a gravity well, a field), " +
                 "upright, a little off the surface. It must be in the NetworkManager's prefab list. Empty = nothing is left behind.")]
        public NetworkObject spawnOnImpact;
        [Tooltip("Spawn On Impact stands on the ground below where it lands (up to 10 m down), not on a wall, a vehicle or " +
                 "a claimant it hit. For things that rise from the ground (a zero-g field).")]
        public bool spawnOnGround;

        /// <summary>The push (N·s) a blast gives something of this mass. Away: flat, length 1. Scale: 1 at the centre, 0 at the edge.</summary>
        public Vector3 BlastImpulse(Vector3 away, float scale, float mass) =>
            Vector3.ClampMagnitude((away * blastLaunchSpeed + Vector3.up * blastLift) * (scale * PersonMass), maxBlastSpeed * mass);

        public override ShotPayload OwnerFire(WeaponDefinition def, IShooter shooter, Vector3 origin, Vector3 way)
        {
            var dirs = new Vector3[pellets];
            Vector3 visualStart = shooter.MuzzlePosition;
            for (int i = 0; i < dirs.Length; i++)
            {
                dirs[i] = Spread(way, shooter.IsAiming);
                ProjectileSystem.Instance.Spawn(def, this, origin, dirs[i], shooter.HitMask, shooter.Root, shooter.Vehicle,
                                                shooter.OwnerClientId, authoritative: false, catchUp: 0f, visualStart);
            }
            return new ShotPayload { Origin = origin, Way = way, Directions = dirs };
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
            for (int i = 0; i < shot.Directions.Length; i++)
                ProjectileSystem.Instance.Spawn(def, this, shot.Origin, shot.Directions[i], shooter.HitMask, shooter.Root,
                                                shooter.Vehicle, shooter.OwnerClientId, authoritative: true, catchUp, shot.Origin);
            shot.CatchUp = catchUp;
        }

        public override void Present(WeaponDefinition def, IShooter shooter, in ShotPayload shot)
        {
            if (shot.Directions == null) return;
            float catchUp = shooter.CatchUpFrom(shot.CatchUp);
            Vector3 visualStart = shooter.MuzzlePosition;
            for (int i = 0; i < shot.Directions.Length; i++)
                ProjectileSystem.Instance.Spawn(def, this, shot.Origin, shot.Directions[i], shooter.HitMask, shooter.Root,
                                                shooter.Vehicle, shooter.OwnerClientId, authoritative: false, catchUp, visualStart);
        }

        public override void Validate(WeaponDefinition def)
        {
            if (visual == null)
                Debug.LogWarning($"[WeaponDefinition] {def.name}: fires projectiles but has no Visual, so they're invisible.", def);
        }
    }
}
