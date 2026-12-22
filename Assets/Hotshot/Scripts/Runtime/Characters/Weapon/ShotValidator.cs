using UnityEngine;
using Hotshot.Combat;

namespace Hotshot.Characters
{
    /// <summary>
    /// SERVER ONLY: the server's rules for one mod gun form a character has on. Plain C#, owned by CharacterShooting
    /// (one per family, rebuilt when the form changes). Keeps the server's own fire-rate clock and checks each claim
    /// a client sends. Ammo is the family's pool, checked by CharacterShooting.
    /// Knows nothing about networking: CharacterShooting checks who sent a shot, this checks whether it's plausible.
    /// </summary>
    public sealed class ShotValidator
    {
        public enum Verdict
        {
            Accept,
            Reject,             // malformed or implausible: drop it silently
            RejectAndResync,    // plausible but not allowed right now (too fast): tell the owner its shot won't count
        }

        private readonly WeaponDefinition _weapon;
        private readonly float _originTolerance;
        private readonly float _hitTolerance;
        private readonly int _burstAllowance;

        private float _fireTokens;
        private float _lastTokenTime;

        public ShotValidator(WeaponDefinition weapon, float originTolerance, float hitTolerance,
                             int burstAllowance, float now)
        {
            _weapon = weapon;
            _originTolerance = originTolerance;
            _hitTolerance = hitTolerance;
            _burstAllowance = burstAllowance;

            _fireTokens = 1 + burstAllowance;
            _lastTokenTime = now;
        }

        /// <summary>
        /// Checks one shot (all its pellets) and, if accepted, spends a fire token.
        /// </summary>
        /// <param name="origin">Where the client says the shot started.</param>
        /// <param name="serverEye">Where the server sees that character's eye.</param>
        public Verdict CheckShot(Vector3 origin, Vector3 serverEye, int pelletCount, float now)
        {
            if (pelletCount < 1 || pelletCount > _weapon.pelletsPerShot) return Verdict.Reject;

            // Written as !(a <= b) so NaN from a bad client fails the check.
            if (!((origin - serverEye).sqrMagnitude <= _originTolerance * _originTolerance)) return Verdict.Reject;

            // Token bucket: refills at the weapon's fire rate, so bunched packets still pass.
            _fireTokens = Mathf.Min(1 + _burstAllowance, _fireTokens + (now - _lastTokenTime) / _weapon.firing.interval);
            _lastTokenTime = now;

            if (_fireTokens < 1f) return Verdict.RejectAndResync;

            _fireTokens -= 1f;
            return Verdict.Accept;
        }

        /// <summary>
        /// Checks a claimed hitscan hit on a target and works out its damage. False = don't apply anything.
        /// </summary>
        /// <param name="lineOfSightBlockers">Static world: hits that pass through these are rejected.</param>
        /// <param name="shooter">Ignored by the wall check (the shooter's own colliders).</param>
        /// <param name="vehicle">Ignored by the wall check: the eye is inside the vehicle when seated.</param>
        public bool TryGetHitDamage(Vector3 origin, in ShotHit hit, Health health, ulong attackerClientId,
                                    LayerMask lineOfSightBlockers, Transform shooter, Transform vehicle,
                                    out DamageInfo damage)
        {
            damage = default;
            if (!health.DamagedByPlayers || health.IsDead) return false;
            if (!health.TryGetHitbox(hit.HitboxIndex, out Hitbox hitbox)) return false;

            Vector3 toHit = hit.Point - origin;
            float distance = toHit.magnitude;
            if (!(distance >= 0.01f && distance <= _weapon.damage.range + _hitTolerance)) return false;   // also rejects NaN

            // The shooter sees targets slightly in the past, so allow some slack around the hitbox.
            Vector3 closest = hitbox.Collider.ClosestPoint(hit.Point);
            float tolerance = _hitTolerance + hitbox.ExtraTolerance;
            if (!((closest - hit.Point).sqrMagnitude <= tolerance * tolerance)) return false;

            // No shooting through walls.
            Vector3 direction = toHit / distance;
            if (ShotQuery.Cast(origin, direction, 0f, distance - 0.1f, lineOfSightBlockers, shooter, vehicle, out _)) return false;

            damage = new DamageInfo
            {
                Amount = _weapon.damage.At(distance) * hitbox.Multiplier,
                Point = hit.Point,
                Direction = direction,
                AttackerClientId = attackerClientId,
                Hitbox = hitbox,
                Attacker = shooter,
            };
            return true;
        }
    }
}
