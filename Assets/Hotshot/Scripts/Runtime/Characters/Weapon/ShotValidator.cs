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

        private readonly WeaponDefinition _weapon;
        private readonly float _originTolerance;
        private readonly int _burstAllowance;

        private float _fireTokens;
        private float _lastTokenTime;

        public ShotValidator(WeaponDefinition weapon, float originTolerance, int burstAllowance, float now)
        {
            _weapon = weapon;
            _originTolerance = originTolerance;
            _burstAllowance = burstAllowance;

            _fireTokens = 1 + burstAllowance;
            _lastTokenTime = now;
        }

        /// <summary>
        /// Checks one shot and, if accepted, spends a fire token.
        /// </summary>
        /// <param name="origin">Where the client says the shot started.</param>
        /// <param name="serverEye">Where the server sees that character's eye.</param>
        public Verdict CheckShot(Vector3 origin, Vector3 serverEye, float now)
        {
            // Written as !(a <= b) so NaN from a bad client fails the check.
            if (!((origin - serverEye).sqrMagnitude <= _originTolerance * _originTolerance)) return Verdict.Reject;

            // Token bucket: refills at the weapon's fire rate, so bunched packets still pass.
            _fireTokens = Mathf.Min(1 + _burstAllowance, _fireTokens + (now - _lastTokenTime) / _weapon.firing.interval);
            _lastTokenTime = now;

            if (_fireTokens < 1f) return Verdict.RejectAndResync;

            _fireTokens -= 1f;
            return Verdict.Accept;
        }
    }
}
