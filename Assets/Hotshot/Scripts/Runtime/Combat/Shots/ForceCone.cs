using System.Collections.Generic;
using UnityEngine;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>
    /// SERVER, after a shot is accepted: a form's force cone (ForceConeSettings; the Concusser's). Everything in a short
    /// cone in front of the eye is shoved away, hit by a pellet or not, hardest point-blank, nothing at the far end. The
    /// cone can be flattened (Aspect): wider than it's tall. Characters, teammates included, take it as stopping power
    /// (IShotShove: flinch, stagger, knocked down; or, with Knocks Down, straight down wherever it catches them),
    /// everything else (props, claimants, the vehicle) as a push for its mass. A cone that hurts (a wave's) also damages
    /// whatever has Health, by the same falloff (no friendly fire). Not the shooter, not the vehicle they sit in, not
    /// what a wall shields. Server only, one shot at a time, so its buffers are shared.
    /// </summary>
    public static class ForceCone
    {
        private struct Reach
        {
            public float Distance;
            public Vector3 Point;
            public Hitbox Hitbox;
        }

        private static Collider[] _overlap = new Collider[64];
        private static readonly Dictionary<Health, Reach> _shoved = new();
        private static readonly Dictionary<Health, Reach> _hurt = new();
        private static readonly Dictionary<IWorldBody, Reach> _pushed = new();

        /// <summary>Shove (and with hurts, damage) everything in the cone. Way: the way the shot went (length 1).</summary>
        public static void ServerApply(WeaponDefinition def, ForceConeSettings cone, IShooter shooter, Vector3 origin,
                                       Vector3 way, bool hurts)
        {
            float length = cone.length;
            if (length <= 0f || way == Vector3.zero) return;
            Quaternion facing = Quaternion.LookRotation(way);
            float halfWide = Mathf.Tan(cone.angle * 0.5f * Mathf.Deg2Rad);
            float halfTall = Mathf.Tan(cone.angle * cone.aspect * 0.5f * Mathf.Deg2Rad);
            Transform vehicle = shooter.Vehicle;

            int count;
            while ((count = Physics.OverlapSphereNonAlloc(origin, length, _overlap, shooter.HitMask, QueryTriggerInteraction.Ignore)) == _overlap.Length)
                _overlap = new Collider[_overlap.Length * 2];   // full: there may be more

            GameObject me = shooter.Root.gameObject;
            IWorldBody self = shooter.Body;
            IWorldBody ride = vehicle != null ? vehicle.GetComponentInParent<IWorldBody>() : null;
            _shoved.Clear();
            _hurt.Clear();
            _pushed.Clear();
            for (int i = 0; i < count; i++)
            {
                Collider hit = _overlap[i];
                Hitbox anyHitbox = hit.TryGetComponent(out Hitbox h) && h.Owner != null ? h : null;
                if (anyHitbox != null && anyHitbox.Owner.gameObject == me) continue;   // us
                Hitbox hitbox = anyHitbox != null && anyHitbox.Owner.TryGetComponent(out IShotShove _) ? anyHitbox : null;
                IWorldBody body = hitbox == null ? WorldBodies.Of(hit) : null;
                if (anyHitbox == null && body == null) continue;   // the ground, a wall
                if (body != null && (body == self || body == ride)) body = null;
                if (hitbox == null && body == null && (!hurts || anyHitbox == null)) continue;

                Vector3 point = hit.ClosestPoint(origin);
                Vector3 toPoint = point - origin;
                float distance = toPoint.magnitude;
                if (distance > 0.05f && !InCone(Quaternion.Inverse(facing) * toPoint, halfWide, halfTall)) continue;

                var reach = new Reach { Distance = distance, Point = point, Hitbox = anyHitbox };
                if (hurts && anyHitbox != null) KeepNearest(_hurt, anyHitbox.Owner, reach);
                if (hitbox != null) KeepNearest(_shoved, hitbox.Owner, reach);
                else if (body != null) KeepNearest(_pushed, body, reach);
            }

            // A character's own body (its capsule, its ragdoll) is shoved through its hitboxes, not pushed as well.
            foreach (Health health in _shoved.Keys)
                if (health.TryGetComponent(out IWorldBody itsBody)) _pushed.Remove(itsBody);

            foreach ((Health health, Reach reach) in _shoved)
            {
                if (!Clear(shooter, origin, reach, vehicle)) continue;
                if (health.TryGetComponent(out Elements hot)) hot.ServerJolt();
                Vector3 impulse = cone.Impulse(Away(origin, reach, way), Falloff(reach, length), ForceConeSettings.PersonMass);
                if (cone.knocksDown && health.TryGetComponent(out IWorldBody itsBody))
                    itsBody.ServerPush(impulse, reach.Point, ForceMode.Impulse, knockDown: true);   // down, however weak
                else
                    health.GetComponent<IShotShove>().ServerShotShove(reach.Hitbox, impulse, reach.Point);
            }
            foreach ((IWorldBody body, Reach reach) in _pushed)
            {
                if (!Clear(shooter, origin, reach, vehicle)) continue;
                if (body is Component c && c.TryGetComponent(out Elements hot)) hot.ServerJolt();
                body.ServerPush(cone.Impulse(Away(origin, reach, way), Falloff(reach, length), body.Mass), reach.Point, ForceMode.Impulse);
            }
            foreach ((Health health, Reach reach) in _hurt)
            {
                if (!health.DamagedByPlayers || !Clear(shooter, origin, reach, vehicle)) continue;
                health.ServerApplyDamage(new DamageInfo
                {
                    Amount = def.damage.amount * Falloff(reach, length),
                    Point = reach.Point,
                    Direction = Away(origin, reach, way),
                    AttackerClientId = shooter.OwnerClientId,
                    Hitbox = reach.Hitbox,
                    Attacker = shooter.Root,
                });
            }
        }

        /// <summary>Inside the cone: this offset is in the cone's own space (+Z down the middle), within its oval mouth.</summary>
        private static bool InCone(Vector3 local, float halfWide, float halfTall)
        {
            if (local.z <= 0f) return false;
            float across = local.x / (local.z * halfWide), up = local.y / (local.z * halfTall);
            return across * across + up * up <= 1f;
        }

        private static float Falloff(in Reach reach, float length) => Mathf.Clamp01(1f - reach.Distance / length);

        /// <summary>Away from the eye, toward that thing; straight down the shot if it's right on top of us.</summary>
        private static Vector3 Away(Vector3 origin, in Reach reach, Vector3 way) =>
            reach.Distance > 0.05f ? (reach.Point - origin) / reach.Distance : way;

        /// <summary>Nothing solid (the ground, a wall) between the eye and it.</summary>
        private static bool Clear(IShooter shooter, Vector3 origin, in Reach reach, Transform vehicle)
        {
            if (reach.Distance <= 0.05f) return true;
            Vector3 dir = (reach.Point - origin) / reach.Distance;
            if (!ShotQuery.Cast(origin, dir, 0f, reach.Distance - 0.05f, shooter.HitMask, shooter.Root, vehicle, out RaycastHit hit)) return true;
            return WorldBodies.Of(hit.collider) != null || hit.collider.TryGetComponent(out Hitbox _);   // a thing, not the world
        }

        private static void KeepNearest<T>(Dictionary<T, Reach> reached, T what, in Reach reach)
        {
            if (!reached.TryGetValue(what, out Reach was) || reach.Distance < was.Distance) reached[what] = reach;
        }
    }
}
