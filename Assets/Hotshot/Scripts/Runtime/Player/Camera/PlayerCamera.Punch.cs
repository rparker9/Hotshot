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
            _joltApplied = Quaternion.identity;
        }

        private void OnOwnShot()
        {
            WeaponDefinition gun = _shooting != null ? _shooting.Weapon : null;
            if (gun == null) return;

            if (gun.punch.fov > 0f || gun.punch.shake > 0f)
            {
                _punch = 1f;
                _punchFov = gun.punch.fov;
                _punchShake = gun.punch.shake;
                _punchTime = Mathf.Max(gun.punch.time, 0.01f);
            }

            if (gun.punch.joltPitch > 0f || gun.punch.joltYaw > 0f)
            {
                _joltFrequency = gun.punch.joltFrequency;
                _joltDamping = gun.punch.joltDamping;
                _jolt.Kick(new Vector3(gun.punch.joltPitch, gun.punch.joltYaw * _shooting.ShotSide, 0f), _joltFrequency, _joltDamping);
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

        /// <summary>This frame's jolt, to turn the view by (up = negative pitch), scaled down as far as you're aiming.</summary>
        private Quaternion StepJolt(float dt, float ads)
        {
            _jolt.Step(dt, _joltFrequency, _joltDamping);
            if (_jolt.AtRest) return Quaternion.identity;
            Vector3 j = _jolt.Value * Mathf.Lerp(1f, joltWhileAiming, ads);
            return Quaternion.Euler(-j.x, j.y, 0f);
        }
    }
}
