using UnityEngine;
using Hotshot.Combat;

namespace Hotshot.Characters
{
    /// <summary>
    /// SERVER ONLY: the server's rules for one mod gun form a character has on. Plain C#, owned by CharacterShooting
    /// (one per family, rebuilt when the form changes). Keeps the server's own fire-rate clock and checks each claim
    /// a client sends: where it started, and how often. Ammo is the family's pool, checked by CharacterShooting; what a
    /// shot claims (pellets, hits, directions) is checked by its shot type (ServerCheck, ServerFire).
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

        private const float SpinBenefit = 0.15f;   // how much faster than its own count the server lets the barrel be: lag blurs it

        private const float RateSlack = 1.05f;    // times the gun's rate: an honest gun fires at exactly that, and late packets need room to catch up

        private readonly WeaponDefinition _weapon;
        private readonly BarrelSpin _spin;   // the shooter's: outlasts this, so a new form keeps the barrel turning
        private readonly float _originTolerance;
        private readonly int _burstAllowance;

        private float _fireTokens;
        private float _lastTokenTime;

        public ShotValidator(WeaponDefinition weapon, BarrelSpin spin, float originTolerance, int burstAllowance, float now)
        {
            _weapon = weapon;
            _spin = spin;
            _originTolerance = originTolerance;
            _burstAllowance = burstAllowance;

            _fireTokens = Capacity;
            _lastTokenTime = now;
        }

        private float Capacity => _weapon.firing.burstCount + _burstAllowance;

        /// <summary>
        /// Checks one shot and, if accepted, spends a fire token.
        /// </summary>
        /// <param name="origin">Where the client says the shot started.</param>
        /// <param name="serverEye">Where the server sees that character's eye.</param>
        public Verdict CheckShot(Vector3 origin, Vector3 serverEye, float now)
        {
            // Written as !(a <= b) so NaN from a bad client fails the check.
            if (!((origin - serverEye).sqrMagnitude <= _originTolerance * _originTolerance)) return Verdict.Reject;

            // Token bucket: refills at the weapon's fire rate (a burst's rounds each count, over its Interval), and holds
            // a whole burst plus the allowance, so a burst and bunched packets still pass. A gun that spins up refills at the
            // rate its barrel has reached, going by the shots accepted so far.
            FiringSettings firing = _weapon.firing;
            float interval = firing.IntervalAt(Mathf.Min(1f, _spin.IfFired(firing, now) + SpinBenefit));
            _fireTokens = Mathf.Min(Capacity, _fireTokens + (now - _lastTokenTime) * firing.burstCount / interval * RateSlack);
            _lastTokenTime = now;

            if (_fireTokens < 1f) return Verdict.RejectAndResync;

            _fireTokens -= 1f;
            _spin.Fired(firing, now);
            return Verdict.Accept;
        }
    }
}
