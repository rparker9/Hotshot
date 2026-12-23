using System;
using System.Collections.Generic;
using UnityEngine;
using Hotshot.Core;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>
    /// An explosion where the shot lands. Each body caught is pushed once, for its mass, and knocked down, whether or
    /// not it takes damage; each Health takes the weapon's Damage once, falling off to nothing at the edge (no hitbox
    /// multipliers). Both by whichever part of it is closest to the centre. Server only, one at a time: shared buffers.
    /// </summary>
    [Serializable]
    public sealed class BlastEffect : ImpactEffect
    {
        /// <summary>Blast speeds are written for something this heavy (kg): a person.</summary>
        private const float PersonMass = 70f;

        [Tooltip("How far the blast reaches (m). Damage and push fall off linearly to nothing at the edge.")]
        [Unit("m")][Min(0.1f)] public float radius = 3f;
        [Tooltip("How fast a person (70 kg) is thrown away from the centre (m/s), falling to 0 at the edge. " +
                 "Everything else gets the same push for its mass: lighter things fly faster, up to Max Speed, the " +
                 "vehicle barely moves. Knocks characters down and tears claimants loose. 0 = nothing is thrown.")]
        [Unit("m/s")][Min(0f)] public float launchSpeed = 0f;
        [Tooltip("Extra upward speed for a person at the centre (m/s), falling off the same way, so the thrown fly up and out.")]
        [Unit("m/s")][Min(0f)] public float lift = 4f;
        [Tooltip("The fastest a blast throws anything (m/s), however light. Lower = crates fly less far.")]
        [Unit("m/s")][Min(0f)] public float maxSpeed = 20f;

        private struct Reach
        {
            public float Distance;
            public Vector3 Point;
            public Hitbox Hitbox;   // damage only
        }

        private static Collider[] _overlap = new Collider[128];   // grows when a blast catches more
        private static readonly Dictionary<Health, Reach> _hurt = new();
        private static readonly Dictionary<IWorldBody, Reach> _pushed = new();

        /// <summary>The push (N·s) a blast gives something of this mass. Away: flat, length 1. Scale: 1 at the centre, 0 at the edge.</summary>
        public Vector3 Impulse(Vector3 away, float scale, float mass) =>
            Vector3.ClampMagnitude((away * launchSpeed + Vector3.up * lift) * (scale * PersonMass), maxSpeed * mass);

        public override void ServerApply(in Impact impact) =>
            ServerBlast(impact.Point, impact.Weapon.damage.amount, impact.Mask, impact.AttackerClientId, impact.Attacker);

        /// <summary>SERVER: the blast, without a weapon's shot (something going critical).</summary>
        /// <param name="unhurt">Takes no damage, but is thrown. Null = nobody.</param>
        public void ServerBlast(Vector3 center, float damage, int mask, ulong attackerClientId, Transform attacker, Health unhurt = null)
        {
            int count;
            while ((count = Physics.OverlapSphereNonAlloc(center, radius, _overlap, mask, QueryTriggerInteraction.Ignore)) == _overlap.Length)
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

            foreach (IWorldBody body in _pushed.Keys)
                if (body is Component c && c.TryGetComponent(out Elements elements)) elements.ServerJolt();

            if (launchSpeed > 0f)
                foreach ((IWorldBody body, Reach reach) in _pushed)
                {
                    Vector3 away = Vector3.ProjectOnPlane(body.Center - center, Vector3.up);
                    away = away.sqrMagnitude > 1e-4f ? away.normalized : Vector3.zero;   // right on top: straight up
                    body.ServerPush(Impulse(away, Falloff(reach), body.Mass), reach.Point, ForceMode.Impulse, knockDown: true);
                }

            foreach ((Health health, Reach reach) in _hurt)
            {
                if (!health.DamagedByPlayers || health == unhurt) continue;
                health.ServerApplyDamage(new DamageInfo
                {
                    Amount = damage * Falloff(reach),
                    Point = center,
                    Direction = (health.transform.position - center).normalized,
                    AttackerClientId = attackerClientId,
                    Hitbox = reach.Hitbox,
                    Attacker = attacker,
                });
            }
        }

        /// <summary>1 at the centre, 0 at the edge.</summary>
        private float Falloff(in Reach reach) => 1f - Mathf.Clamp01(reach.Distance / radius);

        private static void KeepNearest<T>(Dictionary<T, Reach> reached, T what, in Reach reach)
        {
            if (!reached.TryGetValue(what, out Reach nearest) || reach.Distance < nearest.Distance) reached[what] = reach;
        }
    }
}
