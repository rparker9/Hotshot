using System.Collections.Generic;
using UnityEngine;
using Hotshot.Combat;
using Hotshot.World;

namespace Hotshot.Characters
{
    /// <summary>
    /// A form's force cone (the Concusser's): with each shot, everything in a short cone in front of the eye is shoved
    /// away, hit by a pellet or not, hardest point-blank, nothing at the far end. The cone can be flattened (Cone Aspect):
    /// wider than it's tall. Characters, teammates included, take it as stopping power (IShotShove: flinch, stagger,
    /// knocked down; or, with Cone Knocks Down, straight down wherever it catches them), everything else (props, claimants, the vehicle) as a push for its mass. A wave form's cone also
    /// hurts whatever has Health, by the same falloff (no friendly fire). Not us, not the vehicle we sit in, not what a
    /// wall shields. SERVER, after the shot is validated.
    ///
    /// And its kick: the shooter is thrown back against the shot (OWNER, as it fires: movement is the owner's).
    /// </summary>
    public sealed partial class CharacterShooting
    {
        private struct ConeReach
        {
            public float Distance;
            public Vector3 Point;
            public Hitbox Hitbox;
        }

        private static Collider[] _coneOverlap = new Collider[64];
        private readonly Dictionary<Health, ConeReach> _coneShoved = new();
        private readonly Dictionary<Health, ConeReach> _coneHurt = new();
        private readonly Dictionary<IWorldBody, ConeReach> _conePushed = new();

        /// <summary>SERVER: shove everything in the form's cone. Aim: the way the shot went (length 1).</summary>
        private void ServerForceCone(Vector3 origin, Vector3 aim, Transform vehicle, bool hurts)
        {
            float length = Weapon.coneLength;
            if (length <= 0f || aim == Vector3.zero) return;
            Quaternion facing = Quaternion.LookRotation(aim);
            float halfWide = Mathf.Tan(Weapon.coneAngle * 0.5f * Mathf.Deg2Rad);
            float halfTall = Mathf.Tan(Weapon.coneAngle * Weapon.coneAspect * 0.5f * Mathf.Deg2Rad);

            int count;
            while ((count = Physics.OverlapSphereNonAlloc(origin, length, _coneOverlap, hitMask, QueryTriggerInteraction.Ignore)) == _coneOverlap.Length)
                _coneOverlap = new Collider[_coneOverlap.Length * 2];   // full: there may be more

            IWorldBody self = GetComponent<IWorldBody>();
            IWorldBody ride = vehicle != null ? vehicle.GetComponentInParent<IWorldBody>() : null;
            _coneShoved.Clear();
            _coneHurt.Clear();
            _conePushed.Clear();
            for (int i = 0; i < count; i++)
            {
                Collider hit = _coneOverlap[i];
                Hitbox anyHitbox = hit.TryGetComponent(out Hitbox h) && h.Owner != null ? h : null;
                if (anyHitbox != null && anyHitbox.Owner.gameObject == gameObject) continue;   // us
                Hitbox hitbox = anyHitbox != null && anyHitbox.Owner.TryGetComponent(out IShotShove _) ? anyHitbox : null;
                IWorldBody body = hitbox == null ? WorldBodies.Of(hit) : null;
                if (anyHitbox == null && body == null) continue;   // the ground, a wall
                if (body != null && (body == self || body == ride)) body = null;
                if (hitbox == null && body == null && (!hurts || anyHitbox == null)) continue;

                Vector3 point = hit.ClosestPoint(origin);
                Vector3 toPoint = point - origin;
                float distance = toPoint.magnitude;
                if (distance > 0.05f && !InCone(Quaternion.Inverse(facing) * toPoint, halfWide, halfTall)) continue;

                var reach = new ConeReach { Distance = distance, Point = point, Hitbox = anyHitbox };
                if (hurts && anyHitbox != null) KeepNearest(_coneHurt, anyHitbox.Owner, reach);
                if (hitbox != null) KeepNearest(_coneShoved, hitbox.Owner, reach);
                else if (body != null) KeepNearest(_conePushed, body, reach);
            }

            // A character's own body (its capsule, its ragdoll) is shoved through its hitboxes, not pushed as well.
            foreach (Health health in _coneShoved.Keys)
                if (health.TryGetComponent(out IWorldBody itsBody)) _conePushed.Remove(itsBody);

            foreach ((Health health, ConeReach reach) in _coneShoved)
            {
                if (!Clear(origin, reach, vehicle)) continue;
                Vector3 impulse = Weapon.ConeImpulse(Away(origin, reach, aim), Falloff(reach, length), PersonMass);
                if (Weapon.coneKnocksDown && health.TryGetComponent(out IWorldBody itsBody))
                    itsBody.ServerPush(impulse, reach.Point, ForceMode.Impulse, knockDown: true);   // down, however weak
                else
                    health.GetComponent<IShotShove>().ServerShotShove(reach.Hitbox, impulse, reach.Point);
            }
            foreach ((IWorldBody body, ConeReach reach) in _conePushed)
            {
                if (!Clear(origin, reach, vehicle)) continue;
                body.ServerPush(Weapon.ConeImpulse(Away(origin, reach, aim), Falloff(reach, length), body.Mass), reach.Point, ForceMode.Impulse);
            }
            foreach ((Health health, ConeReach reach) in _coneHurt)
            {
                if (!health.DamagedByPlayers || !Clear(origin, reach, vehicle)) continue;
                health.ServerApplyDamage(new DamageInfo
                {
                    Amount = Weapon.damage.amount * Falloff(reach, length),
                    Point = reach.Point,
                    Direction = Away(origin, reach, aim),
                    AttackerClientId = OwnerClientId,
                    Hitbox = reach.Hitbox,
                    Attacker = transform,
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

        private const float PersonMass = 70f;   // kg: a character's stopping power is written for one

        private static float Falloff(in ConeReach reach, float length) => Mathf.Clamp01(1f - reach.Distance / length);

        /// <summary>Away from the eye, toward that thing; straight down the shot if it's right on top of us.</summary>
        private static Vector3 Away(Vector3 origin, in ConeReach reach, Vector3 aim) =>
            reach.Distance > 0.05f ? (reach.Point - origin) / reach.Distance : aim;

        /// <summary>Nothing solid (the ground, a wall) between the eye and it.</summary>
        private bool Clear(Vector3 origin, in ConeReach reach, Transform vehicle)
        {
            if (reach.Distance <= 0.05f) return true;
            Vector3 way = (reach.Point - origin) / reach.Distance;
            if (!ShotQuery.Cast(origin, way, 0f, reach.Distance - 0.05f, hitMask, transform, vehicle, out RaycastHit hit)) return true;
            return WorldBodies.Of(hit.collider) != null || hit.collider.TryGetComponent(out Hitbox _);   // a thing, not the world
        }

        private static void KeepNearest<T>(Dictionary<T, ConeReach> reached, T what, in ConeReach reach)
        {
            if (!reached.TryGetValue(what, out ConeReach was) || reach.Distance < was.Distance) reached[what] = reach;
        }

        /// <summary>OWNER: the form's kick, thrown back against the shot, as it fires. Not seated, not while down.</summary>
        private void OwnerKick(Vector3 shot)
        {
            if (Weapon.selfLaunchHeight <= 0f || SeatedVehicle() != null) return;
            CharacterMovement movement = _player.Movement;
            if (movement == null || !movement.IsActive) return;
            movement.OwnerLaunch(-shot, Weapon.selfLaunchHeight);
        }
    }
}
