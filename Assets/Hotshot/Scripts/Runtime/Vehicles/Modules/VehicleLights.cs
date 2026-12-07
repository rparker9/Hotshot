using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Brake lights, headlights and tail lights.
    ///
    /// SERVER (Simulate) decides what's on and writes it into VehicleNetState; EVERY MACHINE (Present)
    /// fades the Lights to match. So everyone sees the same lights, and nothing here touches physics.
    ///
    /// Brake lights are on while the driver is slowing down on purpose:
    ///   - the brake (Space) is held
    ///   - reversing (S), which includes pressing S while still rolling forward
    ///   - pressing W while rolling backward
    ///   - drifting and losing speed faster than Drift Brake Decel. There's no brake key for this: a driver
    ///     dabbing the brake mid-drift is faked from how quickly the car is actually slowing down.
    ///   - drift button (VehicleHandling): a flash as the drift starts (a trail-brake dab to throw the weight
    ///     forward), and short flickers when the driver swings the steering hard against the drift (a
    ///     left-foot dab to adjust the angle). Faked too: it reads instantly to anyone watching.
    /// Nobody driving, or parked (double-tap brake) = off: the brake is held, but there's no foot on the pedal.
    ///
    /// Headlights: on/off, toggled by the driver (VehicleSeating.ServerToggleHeadlights). Tail lights follow them.
    ///
    /// Breaking: each light breaks on its own. Damage that lands near a light wears it down, more the closer it lands;
    /// after Light Strength damage it's smashed and stays dark. So shooting out one headlight leaves the other on,
    /// and a corner crash takes out that corner's lights.
    ///   - Bullets (damage with an attacker): within Break Radius of the light, measured in 3D.
    ///   - Crashes (no attacker): within Crash Break Radius, measured flat (seen from above). A crash's contact point
    ///     can be anywhere up the bumper or the tree trunk, so its height says little about what got hit.
    /// Decided on the server, synced as VehicleNetState.BrokenLights.
    /// </summary>
    public sealed class VehicleLights : VehicleModule
    {
        [Header("Lights")]
        [SerializeField] private Light[] brakeLights = new Light[0];
        [SerializeField] private Light[] headlights = new Light[0];
        [Tooltip("Dim rear lights that are on whenever the headlights are. Can be empty.")]
        [SerializeField] private Light[] tailLights = new Light[0];
        [Tooltip("Time for a light to fade fully on or off. 0 = instant. A short fade looks like a bulb and hides flicker.")]
        [Unit("s")][SerializeField, Min(0f)] private float fadeTime = 0.08f;

        [Header("Headlights")]
        [SerializeField] private bool headlightsOnAtStart = true;

        [Header("Drift braking")]
        [Tooltip("While drifting, the brake lights come on when the vehicle loses speed faster than this. " +
                 "Lower = they show on gentler slides. Watch it on the F3 overlay's speed to tune.")]
        [Unit("m/s²")][SerializeField, Min(0f)] private float driftBrakeDecel = 3f;
        [Tooltip("Once a drift turns them on, they stay on at least this long, so they don't flicker.")]
        [Unit("s")][SerializeField, Min(0f)] private float driftBrakeHold = 0.3f;

        [Header("Drift button (VehicleHandling)")]
        [Tooltip("Brake light flash (seconds) when a drift starts. 0 = none.")]
        [Unit("s")][SerializeField, Min(0f)] private float driftEntryFlash = 0.3f;
        [Tooltip("Steering swung against the drift at least this fast (full lock = 1, per second) flickers the brake lights. " +
                 "Lower = flickers on gentler corrections.")]
        [Unit("1/s")][SerializeField, Min(0.1f)] private float counterSteerRate = 4f;
        [Tooltip("Length (seconds) of each counter-steer flicker.")]
        [Unit("s")][SerializeField, Min(0f)] private float counterSteerFlicker = 0.12f;
        [Tooltip("Minimum gap (seconds) between counter-steer flickers, so a sawing wheel blinks instead of staying lit.")]
        [Unit("s")][SerializeField, Min(0f)] private float counterSteerGap = 0.25f;

        [Header("Breaking")]
        [Tooltip("Damage a light takes before it's smashed. A rifle round (~30) on the lamp breaks it at 25.")]
        [SerializeField, Min(0.1f)] private float lightStrength = 25f;
        [Tooltip("Bullets further than this (m) from a light don't touch it. Closer in counts for more: " +
                 "full at the light, nothing at this distance.")]
        [Unit("m")][SerializeField, Min(0.01f)] private float breakRadius = 0.45f;
        [Tooltip("Crashes further than this (m) from a light, measured flat (ignoring height), don't touch it. " +
                 "Bigger than Break Radius: a crash's contact point is rough, and a crash crumples a wide area.")]
        [Unit("m")][SerializeField, Min(0.01f)] private float crashBreakRadius = 0.9f;

        [Header("Emissive Materials")]
        [SerializeField] private Material[] emissives = new Material[0];

        /// <summary>Pressing W counts as braking only when rolling backward faster than this (m/s).</summary>
        private const float RollingBackSpeed = 0.5f;
        /// <summary>Time constant (s) for smoothing speed loss: physics steps are noisy.</summary>
        private const float DecelSmoothing = 0.15f;
        /// <summary>Handbrake slide (0..1) above which we count as drifting.</summary>
        private const float DriftingSlide = 0.1f;

        // Every machine: each light's intensity as set in the prefab = its "full on".
        private float[] _brakeFull, _headFull, _tailFull;

        // Every machine: every light, in bit order (brake lights, headlights, tail lights), and how many are broken.
        private Light[] _all;
        private uint _brokenShown;

        // Server: health left per light (index as in _all), and which are broken
        private float[] _lightHealth;
        private uint _broken;
        private VehicleDamage _damage;
        private bool _subscribed;

        // Server
        private VehicleHandling _handling;
        private bool _headlightsOn;
        private float _lastSpeed;
        private float _speedLoss;        // smoothed, m/s²
        private float _driftHold;        // seconds left of drift brake lights
        private int _lastDriftDir;
        private float _lastSteer;
        private float _flickerGap;       // seconds until another counter-steer flicker is allowed

        public override int Order => VehicleModuleOrder.Lights;

        protected override void OnBind()
        {
            _handling = Vehicle.GetModule<VehicleHandling>();
            if (_handling == null)
                Debug.LogError($"[VehicleLights] {Vehicle.name}: no VehicleHandling, so drift braking can't show.", this);

            _brakeFull = FullIntensities(brakeLights, nameof(brakeLights));
            _headFull = FullIntensities(headlights, nameof(headlights));
            _tailFull = FullIntensities(tailLights, nameof(tailLights));

            _headlightsOn = headlightsOnAtStart;

            _all = new Light[brakeLights.Length + headlights.Length + tailLights.Length];
            brakeLights.CopyTo(_all, 0);
            headlights.CopyTo(_all, brakeLights.Length);
            tailLights.CopyTo(_all, brakeLights.Length + headlights.Length);
            if (_all.Length > 32)
                Debug.LogError($"[VehicleLights] {Vehicle.name}: {_all.Length} lights, but only 32 can break separately. " +
                               "The rest never break.", this);
            _lightHealth = new float[_all.Length];
            for (int i = 0; i < _lightHealth.Length; i++) _lightHealth[i] = lightStrength;
            _broken = 0;

            // Emissive materials: on when the lights are on, off when they're off. This is purely cosmetic.
            bool emissiveOn = _headlightsOn;
            for (int i = 0; i < emissives.Length; i++)
            {
                if (emissives[i] == null) continue;
                emissives[i].SetFloat("_EMISSION", emissiveOn ? 1f : 0f);
            }
        }

        // ============================================================
        // SERVER
        // ============================================================

        private void OnDestroy()
        {
            if (_subscribed && _damage != null && _damage.Health != null)
                _damage.Health.Damaged -= OnDamaged;
        }

        /// <summary>Every machine: how many lights are smashed, of how many.</summary>
        public int BrokenCount => CountBits(_brokenShown);
        public int LightCount => _all != null ? Mathf.Min(_all.Length, 32) : 0;

        /// <summary>SERVER: damage near a light wears it down; past Light Strength it's smashed for good.</summary>
        private void OnDamaged(Hotshot.Combat.DamageInfo damage)
        {
            if (!Vehicle.IsServer || damage.Amount <= 0f) return;

            bool crash = damage.AttackerClientId == VehicleDamage.NoAttacker;
            float radius = crash ? crashBreakRadius : breakRadius;
            Transform root = Vehicle.transform;
            Vector3 hit = root.InverseTransformPoint(damage.Point);

            int count = Mathf.Min(_all.Length, 32);
            for (int i = 0; i < count; i++)
            {
                uint bit = 1u << i;
                if ((_broken & bit) != 0 || _all[i] == null) continue;

                Vector3 offset = root.InverseTransformPoint(_all[i].transform.position) - hit;
                if (crash) offset.y = 0f;   // flat: contact heights are unreliable
                float distance = offset.magnitude;
                if (distance >= radius) continue;

                _lightHealth[i] -= damage.Amount * (1f - distance / radius);
                if (_lightHealth[i] <= 0f) _broken |= bit;
            }
        }

        private static int CountBits(uint v)
        {
            int n = 0;
            for (; v != 0; v &= v - 1) n++;
            return n;
        }

        /// <summary>SERVER: brake-light dabs for the drift button: a flash on entry, flickers on hard counter-steer.</summary>
        private void DriftButtonFlashes(in VehicleControls controls, float dt)
        {
            _flickerGap = Mathf.Max(0f, _flickerGap - dt);
            if (_handling == null) return;

            int dir = _handling.DriftDirection;
            if (dir != 0 && _lastDriftDir == 0)
                _driftHold = Mathf.Max(_driftHold, driftEntryFlash);

            if (dir != 0 && _lastDriftDir != 0 && dt > 0f)
            {
                // How fast the steering is moving against the drift (positive = countersteering).
                float against = -(controls.Steer - _lastSteer) * dir / dt;
                if (against > counterSteerRate && _flickerGap <= 0f)
                {
                    _driftHold = Mathf.Max(_driftHold, counterSteerFlicker);
                    _flickerGap = counterSteerFlicker + counterSteerGap;
                }
            }

            _lastDriftDir = dir;
            _lastSteer = controls.Steer;
        }

        /// <summary>SERVER: flip the headlights.</summary>
        public void ServerToggleHeadlights()
        {
            if (Vehicle.IsServer) 
                _headlightsOn = !_headlightsOn;
        }

        public override void Simulate(in VehicleControls controls, ref VehicleNetState state, float dt)
        {
            // Hook up to damage on the first server step: at bind time VehicleDamage may not have found its Health yet.
            if (!_subscribed)
            {
                _subscribed = true;
                _damage = Vehicle.Damage;
                if (_damage != null && _damage.Health != null)
                    _damage.Health.Damaged += OnDamaged;   // raised on the server only
                else
                    Debug.LogWarning($"[VehicleLights] {Vehicle.name}: no VehicleDamage with a Health, so the lights can't be broken.", this);
            }

            // Speed loss every step (even when it isn't used), so the smoothing is always warm.
            float speed = Vehicle.Body.linearVelocity.magnitude;
            float loss = dt > 0f ? (_lastSpeed - speed) / dt : 0f;
            _lastSpeed = speed;
            _speedLoss = Mathf.Lerp(_speedLoss, loss, 1f - Mathf.Exp(-dt / DecelSmoothing));

            bool drifting = _handling != null && _handling.HandbrakeSlide > DriftingSlide;
            _driftHold = drifting && _speedLoss > driftBrakeDecel
                ? driftBrakeHold
                : Mathf.Max(0f, _driftHold - dt);

            DriftButtonFlashes(controls, dt);

            bool pedal = (state.Brake > 0f && !state.Parked)  // Space (VehicleHandling ran before us). Parked: no foot on it
                         || controls.Throttle < -0.01f         // reversing, or S against forward motion
                         || (controls.Throttle > 0.01f && Vehicle.ForwardSpeed < -RollingBackSpeed);

            state.BrakeLights = Vehicle.HasControlSource && (pedal || _driftHold > 0f);
            state.Headlights = _headlightsOn;
            state.BrokenLights = _broken;

            // Emissive materials: on when the lights are on, off when they're off. This is purely cosmetic.
            bool emissiveOn = state.BrakeLights || state.Headlights;
            for (int i = 0; i < emissives.Length; i++)
            {
                if (emissives[i] == null) continue;
                emissives[i].SetFloat("_EmissiveOn", emissiveOn ? 1f : 0f);
            }
        }
        // ============================================================
        // EVERY MACHINE
        // ============================================================

        public override void Present(in VehicleNetState state, float dt)
        {
            float step = fadeTime > 0f ? dt / fadeTime : 1f;

            // Smashed lights stay dark whatever the switches say. BrokenLights is synced, so every machine agrees.
            _brokenShown = state.BrokenLights;
            Fade(brakeLights, _brakeFull, state.BrakeLights, 0, step);
            Fade(headlights, _headFull, state.Headlights, brakeLights.Length, step);
            Fade(tailLights, _tailFull, state.Headlights, brakeLights.Length + headlights.Length, step);
        }

        /// <summary>
        /// Moves each light toward full or off (off if it's broken); a light at zero is disabled (no cost, no shadows).
        /// firstBit = where this array starts in the BrokenLights bits.
        /// </summary>
        private void Fade(Light[] lights, float[] full, bool on, int firstBit, float step)
        {
            for (int i = 0; i < lights.Length; i++)
            {
                Light light = lights[i];
                if (light == null) continue;

                int bit = firstBit + i;
                bool broken = bit < 32 && (_brokenShown & (1u << bit)) != 0;
                light.intensity = Mathf.MoveTowards(light.intensity, on && !broken ? full[i] : 0f, full[i] * step);
                light.enabled = light.intensity > 0f;
            }
        }

        private float[] FullIntensities(Light[] lights, string field)
        {
            var full = new float[lights.Length];
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i] == null)
                    Debug.LogError($"[VehicleLights] {Vehicle.name}: {field} element {i} is empty.", this);
                else
                    full[i] = lights[i].intensity;
            }
            return full;
        }
    }
}
