using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Audio;
using Hotshot.Core;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>
    /// Simulates projectiles as plain data (no NetworkObjects, no Rigidbodies).
    ///
    /// Every machine runs its own copies:
    ///  - Authoritative (server only): invisible, deals damage.
    ///  - Cosmetic (every client, host included): visible, only plays impact FX.
    /// Both start from the same origin and direction, so they fly the same arc. They can disagree
    /// slightly against moving targets, which only affects FX, never damage.
    /// </summary>
    public sealed class ProjectileSystem : MonoBehaviour
    {
        private static ProjectileSystem _instance;
        public static ProjectileSystem Instance
        {
            get
            {
                if (_instance == null)
                {
                    var go = new GameObject("[ProjectileSystem]");
                    DontDestroyOnLoad(go);
                    _instance = go.AddComponent<ProjectileSystem>();
                }
                return _instance;
            }
        }

        // How long the visual takes to slide from the muzzle onto the true (eye-line) path.
        private const float VisualConvergeTime = 0.15f;

        private sealed class Projectile
        {
            public WeaponDefinition Def;
            public ProjectileShot Shot;
            public Vector3 Position;
            public Vector3 Velocity;
            public float Age;
            public int Mask;
            public Transform IgnoreShooter;
            public Transform IgnoreVehicle;
            public ulong AttackerClientId;
            public bool Authoritative;
            public Transform Visual;
            public Vector3 VisualOffset;
        }

        private readonly List<Projectile> _active = new();
        private Collider[] _overlap = new Collider[128];   // grows when a blast catches more

        /// <summary>Where a blast reaches something: its nearest collider to the centre.</summary>
        private struct Reach
        {
            public float Distance;
            public Vector3 Point;
            public Hitbox Hitbox;   // damage only
        }
        private readonly Dictionary<Health, Reach> _hurt = new();
        private readonly Dictionary<IWorldBody, Reach> _pushed = new();

        public void Spawn(WeaponDefinition def, ProjectileShot shot, Vector3 origin, Vector3 direction, int mask,
                          Transform ignoreShooter, Transform ignoreVehicle, ulong attackerClientId, bool authoritative,
                          float catchUp, Vector3 visualStart)
        {
            var p = new Projectile
            {
                Def = def,
                Shot = shot,
                Position = origin,
                Velocity = direction.normalized * shot.speed,
                Mask = mask,
                IgnoreShooter = ignoreShooter,
                IgnoreVehicle = ignoreVehicle,
                AttackerClientId = attackerClientId,
                Authoritative = authoritative,
                VisualOffset = visualStart - origin,
            };

            if (!authoritative && shot.visual != null)
                p.Visual = FxPool.Play(shot.visual, visualStart, Quaternion.LookRotation(p.Velocity),
                                       life: shot.lifetime + 1f, waitsForRelease: true).transform;   // released when it lands; the life is a backstop

            // Fast-forward to make up for network delay, so this copy lines up with the shooter's.
            if (catchUp > 0f && Step(p, catchUp))
            {
                Kill(p);
                return;
            }

            _active.Add(p);
            UpdateVisual(p);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                Projectile p = _active[i];
                if (Step(p, dt))
                {
                    Kill(p);
                    _active.RemoveAt(i);
                }
                else
                {
                    UpdateVisual(p);
                }
            }
        }

        /// <summary>Advances one step. Returns true when the projectile is finished (hit or expired).</summary>
        private bool Step(Projectile p, float dt)
        {
            Vector3 gravity = Physics.gravity * p.Shot.gravityScale;
            Vector3 next = p.Position + p.Velocity * dt + 0.5f * dt * dt * gravity;
            Vector3 delta = next - p.Position;
            float length = delta.magnitude;

            if (length > 0f &&
                ShotQuery.Cast(p.Position, delta / length, p.Shot.radius, length, p.Mask,
                                p.IgnoreShooter, p.IgnoreVehicle, out RaycastHit hit))
            {
                p.Position = hit.point;
                Impact(p, hit);
                return true;
            }

            p.Position = next;
            p.Velocity += gravity * dt;
            p.Age += dt;
            return p.Age >= p.Shot.lifetime;
        }

        private void Impact(Projectile p, RaycastHit hit)
        {
            if (p.Authoritative)
            {
                ApplyDamage(p, hit);
                ServerLeaveBehind(p, hit);
                return;
            }

            // Cosmetic copy (every machine, host included): effects only. A body hit directly shows its own impact
            // and flinches; an explosion shows the weapon's (the server knocks down whoever it catches).
            IHitReactor body = null;
            if (p.Shot.explosionRadius <= 0f && hit.collider.TryGetComponent(out Hitbox hitbox))
            {
                body = HitReactions.Of(hitbox);
                body?.Flinch(hit.point, p.Velocity.normalized, HitReactions.Strength(p.Def.damage.amount * hitbox.Multiplier));
            }
            HitReactions.PlayImpact(body, p.Def.fx.impact, p.Def.sound.impact, hit.point, hit.normal, withSound: true);
        }

        private static readonly RaycastHit[] _below = new RaycastHit[16];

        /// <summary>SERVER: the form's Spawn On Impact (a gravity well), where it landed.</summary>
        private static void ServerLeaveBehind(Projectile p, RaycastHit hit)
        {
            if (p.Shot.spawnOnImpact == null) return;
            Vector3 at = p.Shot.spawnOnGround ? GroundBelow(hit.point + hit.normal * 0.1f) : hit.point + hit.normal * 0.1f;
            NetworkObject left = Instantiate(p.Shot.spawnOnImpact, at, Quaternion.identity);
            left.Spawn(destroyWithScene: true);
        }

        /// <summary>The first ground straight below (not a body: a prop, the vehicle, a character), or the point itself.</summary>
        private static Vector3 GroundBelow(Vector3 from)
        {
            const float Reach = 10f;   // m
            int count = Physics.RaycastNonAlloc(from, Vector3.down, _below, Reach, ~0, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            Vector3 ground = from;
            for (int i = 0; i < count; i++)
            {
                RaycastHit below = _below[i];
                if (below.distance >= nearest || WorldBodies.Of(below.collider) != null) continue;
                nearest = below.distance;
                ground = below.point;
            }
            return ground;
        }

        private void ApplyDamage(Projectile p, RaycastHit hit)
        {
            Vector3 direction = p.Velocity.normalized;

            if (p.Shot.explosionRadius <= 0f)
            {
                ImpactPhysics.Push(hit.collider, hit.point, direction, p.Shot.impactImpulse, p.Shot.characterImpulse);

                if (hit.collider.TryGetComponent(out Hitbox hitbox) && hitbox.Owner != null && hitbox.Owner.DamagedByPlayers)
                {
                    hitbox.Owner.ServerApplyDamage(new DamageInfo
                    {
                        Amount = p.Def.damage.amount * hitbox.Multiplier,
                        Point = hit.point,
                        Direction = direction,
                        AttackerClientId = p.AttackerClientId,
                        Hitbox = hitbox,
                        Attacker = p.IgnoreShooter,
                    });
                }
                return;
            }

            Explode(p, hit.point);
        }

        /// <summary>
        /// SERVER: each body caught is pushed once, for its mass, and knocked down, whether or not it takes damage; each
        /// Health is hurt once. Both by whichever part of it is closest to the centre. No hitbox multipliers.
        /// </summary>
        private void Explode(Projectile p, Vector3 center)
        {
            float radius = p.Shot.explosionRadius;
            int count;
            while ((count = Physics.OverlapSphereNonAlloc(center, radius, _overlap, p.Mask, QueryTriggerInteraction.Ignore)) == _overlap.Length)
                _overlap = new Collider[_overlap.Length * 2];   // full: there may be more

            _hurt.Clear();
            _pushed.Clear();
            for (int i = 0; i < count; i++)
            {
                IWorldBody body = WorldBodies.Of(_overlap[i]);
                Health health = _overlap[i].TryGetComponent(out Hitbox hitbox) ? hitbox.Owner : null;
                if (body == null && health == null) continue;   // the ground, a wall

                Vector3 point = _overlap[i].ClosestPoint(center);
                var reach = new Reach { Distance = Vector3.Distance(center, point), Point = point, Hitbox = hitbox };
                if (body != null) KeepNearest(_pushed, body, reach);
                if (health != null) KeepNearest(_hurt, health, reach);
            }

            if (p.Shot.blastLaunchSpeed > 0f)
                foreach ((IWorldBody body, Reach reach) in _pushed)
                {
                    Vector3 away = Vector3.ProjectOnPlane(body.Center - center, Vector3.up);
                    away = away.sqrMagnitude > 1e-4f ? away.normalized : Vector3.zero;   // right on top: straight up
                    body.ServerPush(p.Shot.BlastImpulse(away, Falloff(reach, radius), body.Mass), reach.Point,
                                    ForceMode.Impulse, knockDown: true);
                }

            foreach ((Health health, Reach reach) in _hurt)
            {
                if (!health.DamagedByPlayers) continue;
                health.ServerApplyDamage(new DamageInfo
                {
                    Amount = p.Def.damage.amount * Falloff(reach, radius),
                    Point = center,
                    Direction = (health.transform.position - center).normalized,
                    AttackerClientId = p.AttackerClientId,
                    Hitbox = reach.Hitbox,
                    Attacker = p.IgnoreShooter,
                });
            }
        }

        /// <summary>1 at the centre, 0 at the edge.</summary>
        private static float Falloff(in Reach reach, float radius) => 1f - Mathf.Clamp01(reach.Distance / radius);

        private static void KeepNearest<T>(Dictionary<T, Reach> reached, T what, in Reach reach)
        {
            if (!reached.TryGetValue(what, out Reach nearest) || reach.Distance < nearest.Distance) reached[what] = reach;
        }

        private void UpdateVisual(Projectile p)
        {
            if (p.Visual == null) return;
            float offsetScale = 1f - Mathf.Clamp01(p.Age / VisualConvergeTime);
            p.Visual.position = p.Position + p.VisualOffset * offsetScale;
            if (p.Velocity.sqrMagnitude > 0.0001f)
                p.Visual.rotation = Quaternion.LookRotation(p.Velocity);
        }

        private static void Kill(Projectile p)
        {
            if (p.Visual != null) FxPool.Release(p.Visual.gameObject);
        }
    }
}
