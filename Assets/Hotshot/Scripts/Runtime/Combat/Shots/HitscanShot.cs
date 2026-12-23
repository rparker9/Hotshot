using System;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// Instant rays, one per pellet, out to the weapon's Range: "client-reported, server-validated". The shooter traces
    /// and says what each pellet hit; the server checks each claim is plausible (in range, near the hitbox, no wall in
    /// the way) and applies its damage, re-casts to shove what's really there, and runs the force cone. It trusts
    /// clients more than a competitive shooter would, which is fine for co-op.
    /// </summary>
    [Serializable]
    public sealed class HitscanShot : PelletShot
    {
        [Tooltip("Optional cone of force with each shot, hit by a pellet or not. Length 0 = none.")]
        public ForceConeSettings cone = new();

        public override ShotPayload OwnerFire(WeaponDefinition def, IShooter shooter, Vector3 origin, Vector3 way)
        {
            var hits = new ShotHit[pellets];
            for (int i = 0; i < hits.Length; i++)
                hits[i] = Trace(def, shooter, origin, Spread(way, shooter.IsAiming));

            Show(def, shooter, hits);
            return new ShotPayload { Origin = origin, Way = way, Hits = hits };
        }

        public override bool ServerCheck(WeaponDefinition def, ref ShotPayload shot) =>
            shot.Hits != null && PelletCountOk(shot.Hits.Length);

        public override void ServerFire(WeaponDefinition def, IShooter shooter, ref ShotPayload shot)
        {
            ShotHit[] hits = shot.Hits;
            for (int i = 0; i < hits.Length; i++)
            {
                if (!hits[i].HitTarget) continue;
                if (!hits[i].Target.TryGet(out Unity.Netcode.NetworkObject target) || !target.TryGetComponent(out Health health)) continue;
                if (TryGetHitDamage(def, shooter, shot.Origin, hits[i], health, out DamageInfo damage))
                    health.ServerApplyDamage(damage);
            }

            ServerImpacts(def, shooter, shot.Origin, hits);
            ForceCone.ServerApply(def, cone, shooter, shot.Origin, AverageWay(shot.Origin, hits), hurts: false);
        }

        public override void Present(WeaponDefinition def, IShooter shooter, in ShotPayload shot)
        {
            if (shot.Hits != null) Show(def, shooter, shot.Hits);
        }

        private const int ImpactSoundsPerShot = 3;   // a shotgun's pellets land together: a few sounds, not one each

        /// <summary>
        /// Tracers from the muzzle this machine sees, and impacts: a body hit shows its own impact and flinches;
        /// anything else gets the weapon's impact.
        /// </summary>
        private static void Show(WeaponDefinition def, IShooter shooter, ShotHit[] hits)
        {
            Vector3 from = shooter.MuzzlePosition;
            int sounds = 0;

            for (int i = 0; i < hits.Length; i++)
            {
                if (def.fx.tracer != null)
                    FxPool.Play(def.fx.tracer, from, Quaternion.identity).Init(from, hits[i].Point);

                if (!hits[i].HitSurface)
                    continue;

                IHitReactor body = null;
                if (hits[i].HitTarget && TryGetHitbox(hits[i], out Hitbox hitbox))
                {
                    body = HitReactions.Of(hitbox);
                    body?.Flinch(hits[i].Point, (hits[i].Point - from).normalized,
                                 HitReactions.Strength(def.damage.amount * hitbox.Multiplier));
                }
                Vector3 point = hits[i].Point, normal = hits[i].Normal;
                Collider on = body == null ? FindMoving(shooter, ref point, ref normal) : null;
                if (HitReactions.PlayImpact(body, def.fx.impact, def.sound.impact, point, normal,
                                            withSound: sounds < ImpactSoundsPerShot, worldOnBodies: def.fx.impactOnBodies, on: on))
                    sounds++;
            }
        }

        /// <summary>
        /// The moving thing (a crate, the truck) at a reported hit, so its impact can move with it; null for the ground or a
        /// wall. The message doesn't say what was hit, so each machine looks for itself, and puts the hit on its own copy's
        /// surface, which may be a little way off. Further off than this reaches (something fast, on a slow connection):
        /// not found, and the impact stays where it was reported.
        /// </summary>
        private static Collider FindMoving(IShooter shooter, ref Vector3 point, ref Vector3 normal)
        {
            const float Reach = 0.3f;   // m, either side of the surface
            if (!ShotQuery.Cast(point + normal * Reach, -normal, 0f, Reach * 2f, shooter.HitMask, shooter.Root, shooter.Vehicle,
                                out RaycastHit hit) || hit.collider.attachedRigidbody == null) return null;
            point = hit.point;
            normal = hit.normal;
            return hit.collider;
        }

        /// <summary>The hitbox a hit reports, on this machine's copy of the target (gone if it despawned).</summary>
        private static bool TryGetHitbox(in ShotHit hit, out Hitbox hitbox)
        {
            hitbox = null;
            return hit.Target.TryGet(out Unity.Netcode.NetworkObject target) && target != null &&
                   target.TryGetComponent(out Health health) && health.TryGetHitbox(hit.HitboxIndex, out hitbox);
        }

        /// <summary>One pellet's ray: what it hit, or its end at Range.</summary>
        private static ShotHit Trace(WeaponDefinition def, IShooter shooter, Vector3 origin, Vector3 direction)
        {
            float range = def.damage.range;
            var shot = new ShotHit { Point = origin + direction * range, Normal = -direction };
            if (!ShotQuery.Cast(origin, direction, 0f, range, shooter.HitMask, shooter.Root, shooter.Vehicle, out RaycastHit hit))
                return shot;

            shot.HitSurface = true;
            shot.Point = hit.point;
            shot.Normal = hit.normal;

            if (hit.collider.TryGetComponent(out Hitbox hitbox) && hitbox.Owner != null && hitbox.Owner.NetworkObject != null)
            {
                shot.HitTarget = true;
                shot.Target = hitbox.Owner.NetworkObject;
                shot.HitboxIndex = (byte)hitbox.Index;
            }
            return shot;
        }

        /// <summary>
        /// SERVER: checks a claimed hit on a target and works out its damage. False = don't apply anything.
        /// The shooter sees targets slightly in the past, so the hitbox gets some slack; no shooting through walls.
        /// </summary>
        private static bool TryGetHitDamage(WeaponDefinition def, IShooter shooter, Vector3 origin, in ShotHit hit,
                                            Health health, out DamageInfo damage)
        {
            damage = default;
            if (!health.DamagedByPlayers || health.IsDead) return false;
            if (!health.TryGetHitbox(hit.HitboxIndex, out Hitbox hitbox)) return false;

            float tolerance = shooter.HitTolerance;
            Vector3 toHit = hit.Point - origin;
            float distance = toHit.magnitude;
            if (!(distance >= 0.01f && distance <= def.damage.range + tolerance)) return false;   // also rejects NaN

            Vector3 closest = hitbox.Collider.ClosestPoint(hit.Point);
            float slack = tolerance + hitbox.ExtraTolerance;
            if (!((closest - hit.Point).sqrMagnitude <= slack * slack)) return false;

            Vector3 direction = toHit / distance;
            if (ShotQuery.Cast(origin, direction, 0f, distance - 0.1f, shooter.LineOfSightBlockers, shooter.Root,
                               shooter.Vehicle, out _)) return false;

            damage = new DamageInfo
            {
                Amount = def.damage.At(distance) * hitbox.Multiplier,
                Point = hit.Point,
                Direction = direction,
                AttackerClientId = shooter.OwnerClientId,
                Hitbox = hitbox,
                Attacker = shooter.Root,
            };
            return true;
        }

        /// <summary>
        /// SERVER: each pellet's On Impact effects. Re-casts toward each reported point, so they land on what's actually
        /// there (ignoring the shooter and their vehicle), not whatever the client claims it hit.
        /// </summary>
        private void ServerImpacts(WeaponDefinition def, IShooter shooter, Vector3 origin, ShotHit[] hits)
        {
            if (onImpact == null || onImpact.Count == 0) return;

            for (int i = 0; i < hits.Length; i++)
            {
                if (!hits[i].HitSurface) continue;
                Vector3 toPoint = hits[i].Point - origin;
                float distance = toPoint.magnitude;
                if (!(distance > 0.01f)) continue;   // also rejects NaN
                Vector3 direction = toPoint / distance;

                if (ShotQuery.Cast(origin, direction, 0f, distance + 0.1f, shooter.HitMask, shooter.Root, shooter.Vehicle, out RaycastHit hit))
                {
                    ImpactEffect.ServerApplyAll(onImpact, new Impact
                    {
                        Weapon = def,
                        Point = hit.point,
                        Normal = hit.normal,
                        Direction = direction,
                        Collider = hit.collider,
                        // Stopping power falls off with range like damage.
                        Falloff = def.damage.amount > 0f ? def.damage.At(distance) / def.damage.amount : 1f,
                        Mask = shooter.HitMask,
                        AttackerClientId = shooter.OwnerClientId,
                        Attacker = shooter.Root,
                    });
                }
            }
        }

        /// <summary>The way the shot went: the pellets' average direction (spread evens out).</summary>
        private static Vector3 AverageWay(Vector3 origin, ShotHit[] hits)
        {
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < hits.Length; i++)
            {
                Vector3 toPoint = hits[i].Point - origin;
                if (toPoint.sqrMagnitude > 1e-4f) sum += toPoint.normalized;
            }
            return sum.sqrMagnitude > 1e-6f ? sum.normalized : Vector3.zero;
        }
    }
}
