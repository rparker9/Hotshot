using System.Collections.Generic;
using UnityEngine;
using Hotshot.Audio;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// Simulates projectiles as plain data (no NetworkObjects, no Rigidbodies).
    ///
    /// Every machine runs its own copies:
    ///  - Authoritative (server only): invisible, deals damage.
    ///  - Cosmetic (every client, host included): visible, only plays impact FX.
    /// Both start from the same origin and direction, so they fly the same arc. They can disagree
    /// slightly against moving targets, which only affects FX, never damage. A homing shot's copies each fly to
    /// their own machine's copy of its target (HomingFlight).
    /// A refracting shot's bolt ends at its first hit and leaves shards, projectiles of their own that bounce (RefractSettings).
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
            public HomingFlight Homing;   // steers it; null = flies straight
            public float Damage;          // its direct hit
            public float Life;            // s: gone at this age (a homing one: HomingFlight.Life)
            public Vector3 Fired;         // the way the shot was fired: shards are drawn from it
            public bool IsShard;
            public int BouncesLeft;       // shards
            public Transform GoingThrough;   // shards: the body it just hurt, ignored until it hits something else
            public Transform Visual;
            public Vector3 VisualOffset;
        }

        private readonly List<Projectile> _active = new();

        public void Spawn(WeaponDefinition def, ProjectileShot shot, Vector3 origin, Vector3 direction, int mask,
                          Transform ignoreShooter, Transform ignoreVehicle, ulong attackerClientId, bool authoritative,
                          float catchUp, Vector3 visualStart, Hitbox target = null)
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
                Damage = def.damage.amount,
                Life = shot.lifetime,
                Fired = direction.normalized,
                VisualOffset = visualStart - origin,
            };

            float life = shot.lifetime;
            if (shot.homing.On)
            {
                p.Homing = new HomingFlight(shot.homing, origin, direction.normalized, shot.speed, shot.lifetime, target);
                life = p.Homing.Life;
            }

            if (!authoritative && shot.visual != null)
                p.Visual = FxPool.Play(shot.visual, visualStart, Quaternion.LookRotation(p.Velocity),
                                       life: life + 1f, waitsForRelease: true).transform;   // released when it lands; the life is a backstop
            if (p.Visual != null) ShowBolt(p.Visual, true);   // hidden if this copy last ended with its trail fading

            // Fast-forward to make up for network delay, so this copy lines up with the shooter's.
            if (catchUp > 0f && Advance(p, catchUp))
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
                if (Advance(p, dt))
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

        /// <summary>Moves it on by dt: in one step, or short ones if it homes. Returns true when it's finished.</summary>
        private bool Advance(Projectile p, float dt)
        {
            if (p.Homing == null) return Step(p, dt);
            while (dt > 1e-5f)   // not the crumbs left by rounding
            {
                float step = Mathf.Min(dt, p.Homing.MaxStep);
                dt -= step;
                p.Velocity = p.Homing.Next(p.Position, p.Velocity, p.Age, step);
                if (Step(p, step)) return true;
            }
            return false;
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
                                p.IgnoreShooter, p.IgnoreVehicle, p.GoingThrough, out RaycastHit hit))
            {
                Vector3 way = delta / length;
                Vector3 center = p.Position + way * hit.distance;
                float left = dt * (1f - hit.distance / length);   // of this step, after the hit
                p.Position = hit.point;
                Land(p, hit);
                if (!p.Shot.refract.On || !Refract(p, hit, way, center, left)) return true;

                p.Age += dt - left;
                return p.Age >= p.Life || (left > 1e-5f && Step(p, left));   // the shard flies on
            }

            p.Position = next;
            p.Velocity += gravity * dt;
            p.Age += dt;
            return p.Age >= (p.Homing != null ? p.Homing.Life : p.Life);
        }

        /// <summary>
        /// A refracting shot hit something. The bolt: breaks into shards, and ends. A shard: bounces off, or goes on through
        /// a body, while it has bounces left. Returns true if this projectile flies on.
        /// </summary>
        private bool Refract(Projectile p, RaycastHit hit, Vector3 way, Vector3 center, float left)
        {
            RefractSettings refract = p.Shot.refract;
            Transform body = hit.collider.TryGetComponent(out Hitbox hitbox) && HitReactions.Of(hitbox) != null
                ? hitbox.Owner.transform : null;   // the truck and props have no reactions: shots bounce off them
            Vector3 onward = body != null ? way : Vector3.Reflect(way, hit.normal);
            Vector3 from = body != null ? center : center + hit.normal * 0.02f;   // clear of the surface

            if (!p.IsShard)
            {
                for (int i = 0; i < refract.shards; i++)
                {
                    Vector3 direction = refract.Fan(onward, p.Fired, i);
                    float outward = Vector3.Dot(direction, hit.normal);
                    if (body == null && outward < 0.1f) direction = (direction + hit.normal * (0.1f - outward)).normalized;   // not into the wall
                    AddShard(p, from, direction, body, left);
                }
                return false;
            }

            if (p.BouncesLeft <= 0) return false;
            p.BouncesLeft--;
            p.GoingThrough = body;
            p.Position = from;
            if (body != null) return true;

            p.Velocity = onward * p.Velocity.magnitude;
            if (p.Visual != null)
            {
                p.Visual.GetComponentsInChildren(_streaks);
                foreach (PlasmaStreak streak in _streaks) streak.StartFrom(from);
            }
            return true;
        }

        private void AddShard(Projectile bolt, Vector3 from, Vector3 direction, Transform goingThrough, float left)
        {
            RefractSettings refract = bolt.Shot.refract;
            var p = new Projectile
            {
                Def = bolt.Def,
                Shot = bolt.Shot,
                Position = from,
                Velocity = direction * refract.shardSpeed,
                Mask = bolt.Mask,
                IgnoreShooter = bolt.IgnoreShooter,
                IgnoreVehicle = bolt.IgnoreVehicle,
                AttackerClientId = bolt.AttackerClientId,
                Authoritative = bolt.Authoritative,
                Damage = refract.shardDamage,
                Life = refract.shardRange / refract.shardSpeed,
                Fired = bolt.Fired,
                IsShard = true,
                BouncesLeft = refract.bounces,
                GoingThrough = goingThrough,
            };
            if (!p.Authoritative && p.Shot.visual != null)
            {
                p.Visual = FxPool.Play(p.Shot.visual, from, Quaternion.LookRotation(direction), life: p.Life + 1f, waitsForRelease: true).transform;
                ShowBolt(p.Visual, true);
            }

            if (left > 1e-5f && Step(p, left))   // the rest of the step the bolt broke in
            {
                Kill(p);
                return;
            }
            _active.Add(p);
            UpdateVisual(p);
        }

        private void Land(Projectile p, RaycastHit hit)
        {
            if (p.Authoritative)
            {
                var impact = new Impact
                {
                    Weapon = p.Def,
                    Point = hit.point,
                    Normal = hit.normal,
                    Direction = p.Velocity.normalized,
                    Collider = hit.collider,
                    Falloff = 1f,
                    Mask = p.Mask,
                    AttackerClientId = p.AttackerClientId,
                    Attacker = p.IgnoreShooter,
                };
                if (p.Shot.hitDamage) ServerHitDamage(p, hit, !p.IsShard && ImpactEffect.ServerSparesLimb(p.Shot.onImpact, impact));
                if (!p.IsShard) ImpactEffect.ServerApplyAll(p.Shot.onImpact, impact);   // shards: only their damage, no push, no stagger
                return;
            }

            // Cosmetic copy (every machine, host included): effects only. A body hit directly shows its own impact
            // and flinches; a shell whose blast does the damage shows the weapon's (the server knocks down whoever it catches).
            IHitReactor body = null;
            if (p.Shot.hitDamage && hit.collider.TryGetComponent(out Hitbox hitbox))
            {
                body = HitReactions.Of(hitbox);
                body?.Flinch(hit.point, p.Velocity.normalized, HitReactions.Strength(p.Damage * hitbox.Multiplier));
            }
            HitReactions.PlayImpact(body, p.Def.fx.impact, p.Def.sound.impact, hit.point, hit.normal,
                                    withSound: !p.IsShard || body != null,   // a burst bounces dozens of times: only hits on bodies sound
                                    worldOnBodies: p.Def.fx.impactOnBodies, on: hit.collider);
        }

        /// <summary>SERVER: its damage (the weapon's, or a shard's) to what it hit directly, with its hitbox's multiplier.</summary>
        private static void ServerHitDamage(Projectile p, RaycastHit hit, bool sparesLimb)
        {
            if (!hit.collider.TryGetComponent(out Hitbox hitbox) || hitbox.Owner == null || !hitbox.Owner.DamagedByPlayers) return;
            if (p.Shot.sparesPlayers && hitbox.Owner.IsPlayer) return;
            hitbox.Owner.ServerApplyDamage(new DamageInfo
            {
                Amount = p.Damage * hitbox.Multiplier,
                Point = hit.point,
                Direction = p.Velocity.normalized,
                AttackerClientId = p.AttackerClientId,
                Hitbox = hitbox,
                Attacker = p.IgnoreShooter,
                SparesLimb = sparesLimb,
            });
        }

        private void UpdateVisual(Projectile p)
        {
            if (p.Visual == null) return;
            float offsetScale = 1f - Mathf.Clamp01(p.Age / VisualConvergeTime);
            p.Visual.position = p.Position + p.VisualOffset * offsetScale;
            if (p.Velocity.sqrMagnitude > 0.0001f)
                p.Visual.rotation = Quaternion.LookRotation(p.Velocity);
        }

        /// <summary>
        /// The visual's done. A visual with a trail leaves it to fade where it is (its Time): the bolt itself goes at once
        /// (meshes and plasma streaks hidden, particles cleared), the trail stays, then it all goes back to the pool. No trail: back now.
        /// </summary>
        private static void Kill(Projectile p)
        {
            if (p.Visual == null) return;
            p.Visual.position = p.Position;   // the trail ends where it landed

            float linger = 0f;
            p.Visual.GetComponentsInChildren(_trails);
            foreach (TrailRenderer trail in _trails) linger = Mathf.Max(linger, trail.time);
            if (linger <= 0f)
            {
                FxPool.Release(p.Visual.gameObject);
                return;
            }

            ShowBolt(p.Visual, false);
            p.Visual.GetComponentsInChildren(_systems);
            foreach (ParticleSystem system in _systems) system.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            FxPool.ReleaseAfter(p.Visual.gameObject, linger);
        }

        private static readonly List<TrailRenderer> _trails = new();
        private static readonly List<ParticleSystem> _systems = new();
        private static readonly List<Renderer> _bolt = new();
        private static readonly List<PlasmaStreak> _streaks = new();

        /// <summary>The visual's meshes (a shell) and plasma streaks (a needle): hidden while its trail fades, shown again when it's reused.</summary>
        private static void ShowBolt(Transform visual, bool show)
        {
            visual.GetComponentsInChildren(true, _bolt);
            foreach (Renderer r in _bolt)
                if (r is MeshRenderer || r is SkinnedMeshRenderer) r.enabled = show;
            visual.GetComponentsInChildren(true, _streaks);
            foreach (PlasmaStreak streak in _streaks) streak.enabled = show;   // it hides its own line
        }
    }
}
