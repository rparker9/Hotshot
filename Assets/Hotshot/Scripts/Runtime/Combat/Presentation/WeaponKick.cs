using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// The held gun's kick (CharacterWeaponPose, every body): two springs, kicked each shot, that snap out and settle.
    ///   - Turn (degrees): x = up, y = right (negative = left), z = roll (random either way). Weapon's Kick Pitch,
    ///     Kick Yaw (which way: the shot's ShotSide), Kick Roll; springs at Kick Frequency / Kick Damping.
    ///   - Back (metres, toward the shooter): Kick Back, at Kick Frequency × Back Speed-up, so the gun comes back
    ///     into the shoulder before the muzzle rises.
    /// Each kick's numbers are where one shot alone peaks; quick shots add up, the turn capped at Max Turn.
    /// </summary>
    public sealed class WeaponKick
    {
        private DampedSpring _turn;
        private DampedSpring _back;

        public Vector3 Turn => _turn.Value;
        public float Back => _back.Value.x;

        /// <summary>One shot. Side (-1..1): which way and how far it turns, as a share of the weapon's Kick Yaw.
        /// Strength: how much of the kick (a gun that charges: less for a tap).</summary>
        public void Add(WeaponDefinition def, float side, float backSpeedup, float strength = 1f)
        {
            var peak = new Vector3(def.kick.pitch, def.kick.yaw * side, def.kick.roll * Random.Range(-1f, 1f));
            _turn.Kick(peak * strength, def.kick.frequency, def.kick.damping);
            _back.Kick(new Vector3(def.kick.back * strength, 0f, 0f), def.kick.frequency * backSpeedup, def.kick.damping);
        }

        public void Update(WeaponDefinition def, float dt, float backSpeedup, float maxTurn)
        {
            _turn.Step(dt, def.kick.frequency, def.kick.damping);
            _turn.Clamp(maxTurn);
            _back.Step(dt, def.kick.frequency * backSpeedup, def.kick.damping);
        }

        /// <summary>Stop dead (the body went limp).</summary>
        public void Reset()
        {
            _turn.Reset();
            _back.Reset();
        }
    }
}
