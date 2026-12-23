using System;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// A projectile that bends toward a target (ProjectileShot.homing). The shooter's machine picks the target as it fires
    /// (PickTarget: whatever a shot can hurt nearest the crosshair) and sends it with the shot; every machine then flies its
    /// own copy toward its own copy of that target, orbiting in (HomingFlight, from ProjectileSystem). It never picks the shooter, a vehicle or a
    /// prop (only the Hitbox layer is searched), and a player's never picks another player; it can still hit them all.
    /// </summary>
    [Serializable]
    public sealed class HomingSettings
    {
        private const string HitboxLayer = "Hitbox";

        [Tooltip("How fast it can turn toward its target. Higher = tighter curves, harder to dodge; 0 = no homing.")]
        [Unit("°/s")][Min(0f)] public float turnRate = 0f;
        [Tooltip("How far off the crosshair a target may be. Higher = more forgiving aim.")]
        [Unit("°")][Range(0.5f, 45f)] public float angle = 8f;
        [Tooltip("How far away a target may be when it's fired. Higher = it helps at longer range.")]
        [Unit("m")][Min(1f)] public float range = 50f;

        [Header("Orbit")]
        [Tooltip("How far beside the target it may steer for when its aim was off. Higher = sloppy shots swing wider and circle " +
                 "more; 0 = every shot goes straight in.")]
        [Unit("m")][Min(0f)] public float overshoot = 3f;
        [Tooltip("The target pulls it in from this far. Higher = the orbits start further out; 0 = no orbit, it only steers.")]
        [Unit("m")][Min(0f)] public float pullDistance = 12f;
        [Tooltip("How hard the target pulls. Higher = tighter, quicker circles, and sooner hits.")]
        [Unit("m/s²")][Min(0f)] public float pull = 400f;
        [Tooltip("How quickly it slows while orbiting. Higher = smaller circles; lower = it swings further out.")]
        [Unit("/s")][Min(0f)] public float drag = 3f;
        [Tooltip("It never slows below this while orbiting. Lower = the circles are easier to see.")]
        [Unit("m/s")][Min(1f)] public float orbitSpeed = 40f;
        [Tooltip("How quickly its sideways motion fades while orbiting. Higher = it sinks in sooner; 0 = it circles far longer.")]
        [Unit("/s")][Min(0f)] public float settle = 1f;
        [Tooltip("How long one with a target lasts, from the gun (instead of the shot's Lifetime, if longer). Higher = more time to land.")]
        [Unit("s")][Min(0f)] public float orbitTime = 2.5f;

        [Header("Spiral (no target)")]
        [Tooltip("With nothing to home on it corkscrews. This is how far it flies straight first; 0 = from the muzzle.")]
        [Unit("m")][Min(0f)] public float spiralAfter = 0f;
        [Tooltip("How wide the corkscrew gets, side to side. Higher = wilder; 0 = it flies straight.")]
        [Unit("m")][Min(0f)] public float spiralWidth = 6f;
        [Tooltip("How far it flies before the corkscrew is at its full width, opening evenly on the way. Lower = it opens up sooner.")]
        [Unit("m")][Min(0.1f)] public float spiralGrow = 60f;
        [Tooltip("How far it flies per turn of the corkscrew. Lower = tighter coils.")]
        [Unit("m")][Min(1f)] public float spiralPitch = 15f;
        [Tooltip("How unruly the corkscrews are: each its own width, coil and way round, wavering as it flies. Higher = a wilder " +
                 "swarm; 0 = all the same clean spiral. Orbits and homing aren't affected.")]
        [Range(0f, 1f)] public float spiralChaos = 0.8f;

        public bool On => turnRate > 0f;

        private static Collider[] s_found = new Collider[128];
        private static int s_mask;

        /// <summary>
        /// OWNER: the hitbox nearest the crosshair, inside Angle and Range, with no wall in the way. Null = nothing: it spirals off.
        /// </summary>
        public Hitbox PickTarget(IShooter shooter, Vector3 origin, Vector3 way)
        {
            if (!On || !HasMask()) return null;

            // Everything near the cone; the angle to each decides.
            float radius = range * Mathf.Tan(angle * Mathf.Deg2Rad);
            int count;
            while ((count = Physics.OverlapCapsuleNonAlloc(origin, origin + way * range, radius, s_found, s_mask,
                                                           QueryTriggerInteraction.Ignore)) == s_found.Length)
                s_found = new Collider[s_found.Length * 2];

            Hitbox best = null;
            float bestScore = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                if (!s_found[i].TryGetComponent(out Hitbox hitbox) || !MayTarget(hitbox, shooter)) continue;

                Vector3 middle = s_found[i].bounds.center;
                Vector3 toMiddle = middle - origin;
                float along = Vector3.Dot(toMiddle, way);
                if (along <= 0f || toMiddle.magnitude > range) continue;

                // To its nearest edge, so a big target counts by where it is, not where its middle is. The middle breaks
                // ties between parts the crosshair is already on.
                Vector3 edge = s_found[i].ClosestPoint(origin + way * along);
                float off = Vector3.Angle(way, edge - origin);
                float score = off + Vector3.Angle(way, toMiddle) * 0.1f;
                if (off > angle || score >= bestScore) continue;
                if (Walled(shooter, origin, middle)) continue;

                best = hitbox;
                bestScore = score;
            }
            return best;
        }

        /// <summary>This machine's copy of the target a shot was sent with, or null (none, or it's gone here).</summary>
        public Hitbox FindTarget(in ShotPayload shot, IShooter shooter)
        {
            if (!On || !shot.HasTarget) return null;
            if (!shot.Target.TryGet(out NetworkObject target) || target == null) return null;
            if (!target.TryGetComponent(out Health health) || !health.TryGetHitbox(shot.TargetPart, out Hitbox hitbox)) return null;
            return MayTarget(hitbox, shooter) ? hitbox : null;
        }

        private static bool MayTarget(Hitbox hitbox, IShooter shooter)
        {
            Health health = hitbox.Owner;
            if (health == null || !health.DamagedByPlayers || health.IsDead || health.NetworkObject == null) return false;
            if (health.transform.IsChildOf(shooter.Root)) return false;
            bool playerShot = shooter.Root.TryGetComponent(out NetworkObject self) && self.IsPlayerObject;
            return !(playerShot && health.NetworkObject.IsPlayerObject);   // friendly fire hurts, but it never seeks a teammate
        }

        private static bool Walled(IShooter shooter, Vector3 origin, Vector3 point)
        {
            Vector3 to = point - origin;
            float distance = to.magnitude;
            return distance > 0.1f && ShotQuery.Cast(origin, to / distance, 0f, distance - 0.1f, shooter.LineOfSightBlockers,
                                                     shooter.Root, shooter.Vehicle, out _);
        }

        private static bool HasMask()
        {
            if (s_mask == 0) s_mask = LayerMask.GetMask(HitboxLayer);
            if (s_mask != 0) return true;
            Debug.LogError($"[HomingSettings] There's no '{HitboxLayer}' layer (Project Settings > Tags and Layers), so homing shots fly straight.");
            return false;
        }
    }
}
