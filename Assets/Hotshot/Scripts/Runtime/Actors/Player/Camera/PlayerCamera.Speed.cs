using UnityEngine;
using UnityEngine.Rendering;
using Hotshot.Core;
using Hotshot.Vehicles;
using Hotshot.Characters;

namespace Hotshot.Player
{
    /// <summary>
    /// Speed: sells speed through the driver's third-person camera. Each frame while you drive, it works out how
    /// fast the vehicle is going, and the camera uses it:
    ///   - FOV widens with speed: the full Fov At Top Speed at the engine's top speed, more past it (downhill,
    ///     boosts) at Overspeed Fov, never beyond the hard ceiling Max Fov Add. Accelerating punches it wider
    ///     and braking pulls it in (Accel Fov).
    ///   - The camera drops lower and pulls back with speed, and lags further behind while accelerating.
    ///   - Shake builds near top speed and when the tyres skid.
    ///   - The horizon banks into turns.
    ///   - Each boost burst (VehicleNetState.Bursts) punches: FOV kick, a jolt, and the camera snaps back, all fading
    ///     out over Burst Fade. Added after the smoothing, so it hits at once.
    ///   - Optional: a post-processing profile (motion blur, lens distortion, chromatic aberration...) fades in
    ///     at high speed.
    /// Everything fades in when you take the wheel and out when you leave it. Speed and turn rate come from the
    /// server (VehicleNetState), not from how the local copy moves: a client's copy is moved by network
    /// interpolation, whose uneven steps made the acceleration effects jerk the camera back and forth.
    /// </summary>
    public sealed partial class PlayerCamera
    {
        [Header("Driving: speed")]
        [Tooltip("The speed (m/s) that counts as top speed. 0 = the vehicle's engine top speed (VehicleHandling).")]
        [Unit("m/s")][SerializeField, Min(0f)] private float topSpeedOverride = 0f;
        [Tooltip("How quickly the measured speed follows the real one (per second). Lower = smoother, laggier.")]
        [Unit("1/s")][SerializeField, Min(0.1f)] private float speedSmoothing = 8f;
        [Tooltip("How quickly the measured acceleration follows (per second). Lower = the kick lasts longer.")]
        [Unit("1/s")][SerializeField, Min(0.1f)] private float accelSmoothing = 4f;
        [Tooltip("Seconds for the effects to fade in when you take the wheel, and out when you leave it.")]
        [Unit("s")][SerializeField, Min(0.01f)] private float fadeTime = 0.5f;

        [Header("Driving: field of view")]
        [Tooltip("Degrees added at top speed.")]
        [Unit("°")][SerializeField] private float fovAtTopSpeed = 16f;
        [Tooltip("How the FOV builds from standstill (0) to top speed (1).")]
        [SerializeField] private AnimationCurve fovCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        [Tooltip("Degrees added per m/s above top speed.")]
        [Unit("°/(m/s)")][SerializeField, Min(0f)] private float overspeedFov = 1.5f;
        [Tooltip("Degrees added per m/s² of acceleration (braking takes it away).")]
        [Unit("°/(m/s²)")][SerializeField, Min(0f)] private float accelFov = 0.8f;
        [Tooltip("Limits on the acceleration part: (most taken away when braking, most added when accelerating).")]
        [SerializeField] private Vector2 accelFovLimits = new(-4f, 6f);
        [Tooltip("Hard ceiling: never more than this many degrees added, whatever the speed.")]
        [Unit("°")][SerializeField, Min(0f)] private float maxFovAdd = 26f;
        [Tooltip("How quickly the FOV follows its target (per second).")]
        [Unit("1/s")][SerializeField, Min(0.1f)] private float fovResponse = 6f;

        [Header("Driving: camera position")]
        [Tooltip("Metres the camera pulls back at top speed.")]
        [Unit("m")][SerializeField] private float pullBackAtTopSpeed = 1.2f;
        [Tooltip("Metres the camera drops at top speed. Lower reads faster.")]
        [Unit("m")][SerializeField] private float dropAtTopSpeed = 0.35f;
        [Tooltip("Metres the camera falls behind per m/s² of acceleration (closes in when braking).")]
        [Unit("m/(m/s²)")][SerializeField, Min(0f)] private float accelLag = 0.12f;
        [Tooltip("Limits on the acceleration lag: (closest in, furthest back), metres.")]
        [SerializeField] private Vector2 accelLagLimits = new(-0.6f, 1.2f);

        [Header("Driving: shake")]
        [Tooltip("Fraction of top speed where shake starts.")]
        [Range(0f, 1f)][SerializeField] private float shakeStart = 0.6f;
        [Tooltip("Shake (degrees) at top speed. It keeps growing past top speed, up to twice this.")]
        [Unit("°")][SerializeField, Min(0f)] private float shakeAtTopSpeed = 0.35f;
        [Tooltip("Extra shake (degrees) when the tyres skid fully.")]
        [Unit("°")][SerializeField, Min(0f)] private float skidShake = 0.4f;
        [Tooltip("How fast the shake wobbles (Hz).")]
        [Unit("Hz")][SerializeField, Min(0.1f)] private float shakeFrequency = 12f;

        [Header("Driving: banking")]
        [Tooltip("Degrees the horizon banks per degree/second of turning.")]
        [SerializeField, Min(0f)] private float bankPerTurnRate = 0.04f;
        [Tooltip("Most the horizon banks (degrees).")]
        [Unit("°")][SerializeField, Min(0f)] private float maxBank = 3f;
        [Tooltip("How quickly the bank follows (per second).")]
        [Unit("1/s")][SerializeField, Min(0.1f)] private float bankResponse = 4f;

        [Header("Driving: boost burst")]
        [Tooltip("Degrees of FOV a boost burst kicks in at once (still under Max Fov Add).")]
        [Unit("°")][SerializeField, Min(0f)] private float burstFov = 8f;
        [Tooltip("Shake (degrees) a burst adds at once.")]
        [Unit("°")][SerializeField, Min(0f)] private float burstShake = 0.6f;
        [Tooltip("Metres the camera snaps back on a burst, then catches up.")]
        [Unit("m")][SerializeField, Min(0f)] private float burstPullBack = 0.8f;
        [Tooltip("Seconds the burst punch takes to fade out.")]
        [Unit("s")][SerializeField, Min(0.05f)] private float burstFade = 0.6f;

        [Header("Driving: post-processing (optional)")]
        [Tooltip("A profile with the high-speed look (motion blur, lens distortion, chromatic aberration, vignette). " +
                 "Empty = none. It's put on a global Volume on this machine only.")]
        [SerializeField] private VolumeProfile speedProfile;
        [Tooltip("Fraction of top speed where the profile starts fading in, and where it's full.")]
        [SerializeField] private Vector2 profileRange = new(0.6f, 1.15f);
        [SerializeField] private float profilePriority = 50f;

        private Volume _volume;

        private VehicleSeat _seat;
        private Vehicle _vehicle;
        private float _topSpeed;
        private float _lastNetSpeed;    // the synced speed when it last changed...
        private float _lastNetTime;     // ...and when
        private bool _hasLast;
        private byte _lastBursts;       // the synced burst count last seen
        private float _burst;           // 1 on a burst, fading to 0 over Burst Fade

        private float _active;          // 0..1, fades in while driving
        private float _speed;           // smoothed forward speed, m/s
        private float _accel;           // smoothed forward acceleration, m/s²
        private float _accelTarget;     // latest acceleration sample, m/s²
        private float _yawRate;         // smoothed, °/s
        private float _fov, _bank;
        private float _shakeSeed;

        // Added to the seat camera's distance and focus point this frame (third person)
        private float _speedExtraDistance;
        private Vector3 _speedFocusOffset;

        private void InitSpeed() => _shakeSeed = Random.value * 100f;

        private void EnableSpeed()
        {
            if (speedProfile == null) return;
            var go = new GameObject("Speed Volume (local player)");
            go.transform.SetParent(transform, false);
            _volume = go.AddComponent<Volume>();
            _volume.isGlobal = true;
            _volume.priority = profilePriority;
            _volume.sharedProfile = speedProfile;
            _volume.weight = 0f;
        }

        private void DisableSpeed()
        {
            if (_volume != null) Destroy(_volume.gameObject);
            _volume = null;
            _driveFov = 0f;
            _driveTilt = Quaternion.identity;
            _speedExtraDistance = 0f;
            _speedFocusOffset = Vector3.zero;
            _active = 0f;
            _burst = 0f;
        }

        /// <summary>Every frame, before the camera is placed: work out this frame's speed effects.</summary>
        private void UpdateSpeed(float dt)
        {
            CharacterRiding riding = _player != null ? _player.Riding : null;
            if (riding == null || dt <= 0f) return;

            VehicleSeat seat = riding.IsDriving ? riding.CurrentSeat : null;
            bool driving = seat != null && seat.ThirdPerson;
            if (seat != _seat) BindSeat(seat);

            if (_vehicle != null) Measure(dt);
            _active = Mathf.MoveTowards(_active, driving ? 1f : 0f, dt / fadeTime);
            _burst = Mathf.MoveTowards(_burst, 0f, dt / burstFade);
            float punch = _burst * _burst * _active;   // sharp start, soft end

            // How far toward top speed (past 1 when over it).
            float t = _topSpeed > 0f ? Mathf.Max(0f, _speed) / _topSpeed : 0f;
            float ramp = fovCurve.Evaluate(Mathf.Clamp01(t));
            float over = Mathf.Max(0f, _speed - _topSpeed);

            // FOV: speed, overspeed and acceleration, under the hard ceiling.
            float accelPart = Mathf.Clamp(_accel * accelFov, accelFovLimits.x, accelFovLimits.y);
            float fovTarget = Mathf.Min(fovAtTopSpeed * ramp + over * overspeedFov + accelPart, maxFovAdd) * _active;
            _fov = Damp(_fov, fovTarget, fovResponse, dt);

            // Position: pull back and drop with speed, lag behind on acceleration.
            float lag = Mathf.Clamp(_accel * accelLag, accelLagLimits.x, accelLagLimits.y);
            _speedExtraDistance = (pullBackAtTopSpeed * ramp + lag) * _active + burstPullBack * punch;
            _speedFocusOffset = Vector3.down * (dropAtTopSpeed * ramp * _active);

            // Shake: speed near the top, plus skids.
            float speedShake = shakeAtTopSpeed * Mathf.Pow(Mathf.Clamp(Mathf.InverseLerp(shakeStart, 1f, t) + Mathf.Max(0f, t - 1f), 0f, 2f), 2f);
            float skid = _vehicle != null ? _vehicle.State.Skid : 0f;
            float amp = (speedShake + skidShake * skid) * _active + burstShake * punch;
            float time = Time.time * shakeFrequency;
            Vector3 shake = new Vector3(
                (Mathf.PerlinNoise(_shakeSeed, time) - 0.5f) * 2f,
                (Mathf.PerlinNoise(_shakeSeed + 10f, time) - 0.5f) * 2f,
                (Mathf.PerlinNoise(_shakeSeed + 20f, time) - 0.5f) * 2f) * amp;

            // Bank into turns (roll toward the inside).
            float bankTarget = Mathf.Clamp(-_yawRate * bankPerTurnRate, -maxBank, maxBank) * _active;
            _bank = Damp(_bank, bankTarget, bankResponse, dt);

            _driveFov = Mathf.Min(_fov + burstFov * punch, maxFovAdd);
            _driveTilt = Quaternion.Euler(shake.x, shake.y, shake.z + _bank);

            if (_volume != null)
                _volume.weight = Mathf.Clamp01(Mathf.InverseLerp(profileRange.x, profileRange.y, t)) * _active;
        }

        private void BindSeat(VehicleSeat seat)
        {
            _seat = seat;
            if (seat == null) return;   // keep the last vehicle while the effects fade out

            _vehicle = seat.Vehicle != null ? seat.Vehicle.GetComponent<Vehicle>() : null;
            _hasLast = false;
            if (_vehicle == null)
            {
                Debug.LogError($"[PlayerCamera] Seat '{seat.name}' has no Vehicle on its root: no speed effects.", seat);
                return;
            }

            _topSpeed = topSpeedOverride;
            if (_topSpeed <= 0f)
            {
                var engine = _vehicle.GetModule<VehicleHandling>();
                if (engine != null) _topSpeed = engine.TopSpeed;
                else
                {
                    _topSpeed = 20f;
                    Debug.LogError($"[PlayerCamera] '{_vehicle.name}' has no VehicleHandling and Top Speed Override is 0. " +
                                   "Using 20 m/s; set the override.", this);
                }
            }
        }

        private void Measure(float dt)
        {
            VehicleNetState state = _vehicle.State;
            float now = Time.time;

            // Acceleration from the synced speed, sampled only when a new value arrives (it updates at the
            // network tick, not every frame), over the real time between values.
            if (!_hasLast)
            {
                _lastNetSpeed = state.ForwardSpeed;
                _lastNetTime = now;
                _speed = state.ForwardSpeed;
                _lastBursts = state.Bursts;   // no punch for bursts from before we took the wheel
                _hasLast = true;
            }
            else if (!Mathf.Approximately(state.ForwardSpeed, _lastNetSpeed))
            {
                float gap = now - _lastNetTime;
                float sample = gap > 0.005f && gap < 0.5f ? (state.ForwardSpeed - _lastNetSpeed) / gap : 0f;
                _accelTarget = sample;
                _lastNetSpeed = state.ForwardSpeed;
                _lastNetTime = now;
            }
            else if (now - _lastNetTime > 0.25f)
            {
                _accelTarget = 0f;   // no change for a while: steady speed
            }

            if (state.Bursts != _lastBursts)
            {
                _lastBursts = state.Bursts;
                _burst = 1f;
            }

            _speed = Damp(_speed, state.ForwardSpeed, speedSmoothing, dt);
            _accel = Damp(_accel, _accelTarget, accelSmoothing, dt);
            _yawRate = Damp(_yawRate, state.YawRate, speedSmoothing, dt);
        }

        private static float Damp(float current, float target, float rate, float dt) =>
            Mathf.Lerp(current, target, 1f - Mathf.Exp(-rate * dt));
    }
}
