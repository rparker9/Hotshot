using UnityEngine;
using Hotshot.Characters;
using Hotshot.Combat;
using Hotshot.Core;

namespace Hotshot.Player
{
    /// <summary>
    /// The camera's reaction when your own gun fires. First person only. None of it moves your aim (recoil does that):
    ///   - Punch (a form's Punch Fov, Punch Shake, Punch Time; the Concusser has one): the view widens and shakes at
    ///     once, then settles.
    ///   - Jolt (Jolt Pitch, Jolt Yaw, Jolt Frequency, Jolt Damping): a spring that snaps the view up, and to the side
    ///     the shot's recoil went (ShotSide), then springs back: your head taking the shot. Shots ignore it
    ///     (ICharacterView.AimView), so a gun can feel heavy without being harder to aim. Less while aiming.
    ///   - Hum (Hum; the Arc Chainer has one): a steady tremble for as long as it fires, or as it charges. Part of the jolt, so shots
    ///     ignore it too.
    /// </summary>
    public sealed partial class PlayerCamera
    {
        [Header("Jolt (your own shots)")]
        [Tooltip("Share of a gun's Jolt left while aiming down sights. Lower = steadier sights.")]
        [SerializeField, Range(0f, 1f)] private float joltWhileAiming = 0.5f;

        private CharacterShooting _shooting;   // your gun, whose shots punch
        private float _punch;                  // 1 as it fires, fading to 0 over Punch Time
        private float _punchFov, _punchShake, _punchTime = 0.2f;
        private float _punchSeed;

        private DampedSpring _jolt;            // x = up, y = right (degrees)
        private float _joltFrequency = 8f, _joltDamping = 0.5f;   // the last shot's gun's
        private Quaternion _joltApplied = Quaternion.identity;   // this frame's jolt, as added to the camera (AimView takes it off)

        private const float HumIn = 0.1f, HumOut = 0.25f;   // s
        private const float HumSpeed = 22f;                 // shivers a second, about
        private float _humSize, _hum, _humUntil;            // hum: 0..1, eased
        private float _humRate = 1f;                        // the gun's rate of fire at the last shot, as a share of full speed

        private void BindPunch()
        {
            _shooting = _player != null ? _player.Shooting : null;
            if (_shooting != null) _shooting.Fired += OnOwnShot;
            _punchSeed = Random.value * 100f;
        }

        private void UnbindPunch()
        {
            if (_shooting != null) _shooting.Fired -= OnOwnShot;
            _shooting = null;
            _jolt.Reset();
            _hum = _humUntil = 0f;
            _joltApplied = Quaternion.identity;
        }

        private void OnOwnShot()
        {
            WeaponDefinition gun = _shooting != null ? _shooting.Weapon : null;
            if (gun == null) return;

            _humSize = gun.punch.hum;
            _humRate = gun.firing.RateAt(_shooting.Spin);
            _humUntil = Time.time + _shooting.FiringLasts;

            if (gun.punch.fov > 0f || gun.punch.shake > 0f)
            {
                _punch = 1f;
                _punchFov = gun.punch.fov * _shooting.ShotStrength;
                _punchShake = gun.punch.shake * _shooting.ShotStrength;
                _punchTime = Mathf.Max(gun.punch.time, 0.01f);
            }

            if (gun.punch.joltPitch > 0f || gun.punch.joltYaw > 0f)
            {
                _joltFrequency = gun.punch.joltFrequency;
                _joltDamping = gun.punch.joltDamping;
                _jolt.Kick(new Vector3(gun.punch.joltPitch, gun.punch.joltYaw * _shooting.ShotSide, 0f) * _shooting.ShotStrength, _joltFrequency, _joltDamping);
            }
        }

        /// <summary>This frame's punch: extra FOV (°) and a shake to turn the view by.</summary>
        private float Punch(float dt, out Quaternion shake)
        {
            _punch = Mathf.MoveTowards(_punch, 0f, dt / _punchTime);
            float amount = _punch * _punch;   // sharp start, soft end
            float time = Time.time * 30f;
            shake = Quaternion.Euler(
                (Mathf.PerlinNoise(_punchSeed, time) - 0.5f) * 2f * _punchShake * amount,
                (Mathf.PerlinNoise(_punchSeed + 10f, time) - 0.5f) * 2f * _punchShake * amount,
                0f);
            return _punchFov * amount;
        }

        /// <summary>This frame's jolt and hum, to turn the view by (up = negative pitch), scaled down as far as you're aiming.</summary>
        private Quaternion StepJolt(float dt, float ads)
        {
            _jolt.Step(dt, _joltFrequency, _joltDamping);
            bool humming = Time.time < _humUntil;
            float shake = humming ? _humRate : 0f;
            float charge = _shooting != null ? _shooting.ChargeShake : 0f;
            if (charge > 0f)
            {
                _humSize = _shooting.Weapon.punch.hum;
                shake = Mathf.Max(shake, charge);
            }
            _hum = Mathf.MoveTowards(_hum, shake, dt / (shake > 0f ? HumIn : HumOut));
            float hum = _hum * _humSize;
            if (_jolt.AtRest && hum <= 0f) return Quaternion.identity;

            Vector3 j = _jolt.AtRest ? Vector3.zero : _jolt.Value;
            float time = Time.time % 1000f * HumSpeed;
            j.x += (Mathf.PerlinNoise(_punchSeed + 20f, time) - 0.5f) * 2f * hum;
            j.y += (Mathf.PerlinNoise(_punchSeed + 30f, time) - 0.5f) * 2f * hum;
            j *= Mathf.Lerp(1f, joltWhileAiming, ads);
            return Quaternion.Euler(-j.x, j.y, 0f);
        }
    }
}
