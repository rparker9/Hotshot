using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Brakes: the brake, the handbrake and park.
    ///
    /// Brake (controls.Brake): acts on every wheel with "Has Brake" ticked. the power cuts the
    /// engine while it's held, so it always stops the vehicle. How strong it is lives in each
    /// wheel's WheelProfile (Brake Friction).
    ///
    /// Handbrake (controls.Handbrake): for drifting. Wheels with "Slides On Handbrake" ticked (the
    /// rear ones) lose most of their sideways grip (WheelProfile Drift Grip), so steering swings
    /// the back end out. With no gas they also drag, like locked wheels, and the slide only works
    /// when moving. With the gas held they spin instead, like a burnout: no drag, and they keep
    /// sliding even when slow, so holding gas, handbrake and full lock does donuts. The engine
    /// keeps pulling throughout.
    ///
    /// Park (driver double-taps the brake, VehicleSeating.ServerTogglePark): the brake is held fully on with no input,
    /// so the driver can sit still on a slope with nothing pressed. Pressing the gas or reverse drives off and
    /// releases it; another double-tap releases it too. It survives the driver getting out and back in.
    /// </summary>
    public sealed partial class VehicleHandling
    {
        [Header("Brakes")]
        [Tooltip("How fast the brake comes on (per second). 0 = instant. 6 = full in about a sixth of a second; a tap gives a lighter brake.")]
        [Unit("x/s")] [SerializeField] private float brakeResponse = 6f;
        [Tooltip("How fast the brake lets go (per second). 0 = instant.")]
        [Unit("x/s")] [SerializeField] private float brakeReleaseResponse = 0f;

        [Header("Brakes: handbrake")]

        [Tooltip("Brake on the sliding wheels while the handbrake is held off the gas, 0 to 1: slows the drift a little. 0 = slide freely.")]
        [Range(0f, 1f)][SerializeField] private float handbrakeDrag = 0.2f;

        [Tooltip("How fast the handbrake's slide comes on and goes off (per second). 0 = instant. Lower = grip returns more gently after a drift, so it's easier to catch.")]
        [Unit("x/s")] [SerializeField] private float handbrakeResponse = 5f;

        [Tooltip("Off the gas, below this speed (m/s) the handbrake doesn't slide the wheels; it fades in over the next 2 m/s. Stops slides while crawling. On the gas it always slides.")]
        [Unit("m/s")][SerializeField] private float handbrakeMinSpeed = 4f;

        [Header("Brakes: park")]
        [Tooltip("Gas or reverse past this (0..1) releases park, so the driver just drives off.")]
        [Range(0.01f, 1f)][SerializeField] private float driveOffThrottle = 0.1f;

        private float _handbrake;       // server: the handbrake as applied, 0..1
        private bool _parked;           // server

        /// <summary>Server: parked by the driver (brake held on with no input).</summary>
        public bool Parked => _parked;

        /// <summary>SERVER: park, or release park.</summary>
        public void ServerTogglePark()
        {
            if (Vehicle.IsServer) _parked = !_parked;
        }

        /// <summary>Server: how much the handbrake is sliding the rear wheels right now, 0..1 (drifting).</summary>
        public float HandbrakeSlide => _handbrake;

        private void SimulateBrakes(in VehicleControls controls, ref VehicleNetState state, float dt)
        {
            // Driving off releases park (only with a driver: the no-driver controls have no throttle anyway).
            if (_parked && Vehicle.HasControlSource && Mathf.Abs(controls.Throttle) > driveOffThrottle)
                _parked = false;
            state.Parked = _parked;

            float brakeTarget = _parked ? 1f : controls.Brake;
            bool releasing = brakeTarget < state.Brake;
            state.Brake = Ramp(state.Brake, brakeTarget, releasing ? brakeReleaseResponse : brakeResponse, dt);
            // Handbrake with no gas: the rear wheels lock, slide and slow down (only when moving).
            // Handbrake with gas: they spin instead, so they keep sliding even when slow, and don't drag: donuts.
            float gas = Mathf.Clamp01(controls.Throttle);
            float fast = Mathf.InverseLerp(handbrakeMinSpeed, handbrakeMinSpeed + 2f, Mathf.Abs(Vehicle.ForwardSpeed));
            float slide = controls.Handbrake * Mathf.Max(fast, gas);
            _handbrake = Ramp(_handbrake, slide, handbrakeResponse, dt);

            foreach (var wheel in Vehicle.Wheels)
            {
                float brake = wheel.HasBrake ? state.Brake : 0f;
                if (wheel.SlidesOnHandbrake)
                    brake = Mathf.Max(brake, _handbrake * handbrakeDrag * (1f - gas));

                wheel.BrakeInput = brake;
                wheel.HandbrakeInput = wheel.SlidesOnHandbrake ? _handbrake : 0f;
            }
        }

        /// <summary>Moves toward the target at a rate per second; a rate of 0 jumps straight there.</summary>
        private static float Ramp(float current, float target, float rate, float dt) =>
            rate > 0f ? Mathf.MoveTowards(current, target, rate * dt) : target;
    }
}
