using UnityEngine;
using Hotshot.Combat;

namespace Hotshot.Characters
{
    /// <summary>
    /// SERVER ONLY: the server's rules for one gun a character carries. Plain C#, owned by CharacterShooting (one per slot).
    /// Keeps the server's own copy of ammo, reload and fire rate, and checks each claim a client sends.
    /// Knows nothing about networking: CharacterShooting checks who sent a shot, this checks whether it's plausible.
    /// </summary>
    public sealed class ShotValidator
    {
        public enum Verdict
        {
            Accept,
            Reject,             // malformed or implausible: drop it silently
            RejectAndResync,    // plausible but not allowed right now (reloading, empty, too fast): tell the owner our ammo
        }

        private readonly WeaponDefinition _weapon;
        private readonly float _originTolerance;
        private readonly float _hitTolerance;
        private readonly int _burstAllowance;

        private float _fireTokens;
        private float _lastTokenTime;
        private float _reloadEnd = -1f;

        /// <summary>The server's view of the magazine.</summary>
        public int Ammo { get; private set; }

        /// <param name="loaded">Rounds in the magazine when this gun came into the character's hands.</param>
        public ShotValidator(WeaponDefinition weapon, int loaded, float originTolerance, float hitTolerance,
                             int burstAllowance, float now)
        {
            _weapon = weapon;
            _originTolerance = originTolerance;
            _hitTolerance = hitTolerance;
            _burstAllowance = burstAllowance;

            Ammo = loaded;
            _fireTokens = 1 + burstAllowance;
            _lastTokenTime = now;
        }

        /// <summary>The owner started a reload. Ignored if one is already running.</summary>
        public void BeginReload(float now)
        {
            if (_reloadEnd >= 0f) return;
            // 10% leniency so jitter doesn't reject the first shot after a reload.
            _reloadEnd = now + _weapon.reloadTime * 0.9f;
        }

        /// <summary>The owner put this gun away mid-reload: the reload never finishes.</summary>
        public void CancelReload() => _reloadEnd = -1f;

        /// <summary>A reload has run its time and is waiting for its rounds (FinishReload).</summary>
        public bool ReloadDue(float now) => _reloadEnd >= 0f && now >= _reloadEnd;

        /// <summary>Rounds needed to fill the magazine.</summary>
        public int RoundsMissing => _weapon.magazineSize - Ammo;

        /// <summary>End the reload, adding these rounds (taken from the character's reserve) to the magazine.</summary>
        public void FinishReload(int rounds)
        {
            Ammo = Mathf.Min(_weapon.magazineSize, Ammo + rounds);
            _reloadEnd = -1f;
        }

        /// <summary>
        /// Checks one shot (all its pellets) and, if accepted, spends a round and a fire token.
        /// </summary>
        /// <param name="origin">Where the client says the shot started.</param>
        /// <param name="serverEye">Where the server sees that character's eye.</param>
        public Verdict CheckShot(Vector3 origin, Vector3 serverEye, int pelletCount, float now)
        {
            if (pelletCount < 1 || pelletCount > _weapon.pelletsPerShot) return Verdict.Reject;

            // Written as !(a <= b) so NaN from a bad client fails the check.
            if (!((origin - serverEye).sqrMagnitude <= _originTolerance * _originTolerance)) return Verdict.Reject;

            // Token bucket: refills at the weapon's fire rate, so bunched packets still pass.
            _fireTokens = Mathf.Min(1 + _burstAllowance, _fireTokens + (now - _lastTokenTime) / _weapon.fireInterval);
            _lastTokenTime = now;

            if (_reloadEnd >= 0f || Ammo <= 0 || _fireTokens < 1f) return Verdict.RejectAndResync;

            _fireTokens -= 1f;
            Ammo--;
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
            if (!(distance >= 0.01f && distance <= _weapon.range + _hitTolerance)) return false;   // also rejects NaN

            // The shooter sees targets slightly in the past, so allow some slack around the hitbox.
            Vector3 closest = hitbox.Collider.ClosestPoint(hit.Point);
            float tolerance = _hitTolerance + hitbox.ExtraTolerance;
            if (!((closest - hit.Point).sqrMagnitude <= tolerance * tolerance)) return false;

            // No shooting through walls.
            Vector3 direction = toHit / distance;
            if (ShotQuery.Cast(origin, direction, 0f, distance - 0.1f, lineOfSightBlockers, shooter, vehicle, out _)) return false;

            damage = new DamageInfo
            {
                Amount = _weapon.DamageAt(distance) * hitbox.Multiplier,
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
