using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Power: an engine with a "self-shifting gearbox", constant power with a force cap, split across the driven wheels.
    /// Force = min(maxForce, power / speed), so it pulls hardest when slow (climbing a hill, starting from a stop) and
    /// eases off as it speeds up, like low vs high gear. Braking cuts it; a damaged front loses some; wrecked, none.
    ///
    /// Sizing:
    ///   maxForce ≈ total mass × 9.81 × (sin(steepest slope) + 0.03)
    ///     e.g. 450 kg up 25° ≈ 2000 N
    ///   enginePower = how fast it climbs and cruises; top speed is where power runs out.
    /// The drive wheels' grip still caps the force (they spin on mud or steep slopes).
    /// </summary>
    public sealed partial class VehicleHandling
    {
        [Header("Engine")]
        [Tooltip("Most force the engine can ever push with (N): decides the steepest hill it can climb from a stop")]
        [Unit("N")] [SerializeField] private float maxForce = 3500f;

        [Tooltip("Engine power (W). Higher = climbs and accelerates faster at speed.")]
        [Unit("W")] [SerializeField] private float enginePower = 30000f;

        [Tooltip("Force cap when reversing (N)")]
        [Unit("N")] [SerializeField] private float reverseForce = 1800f;

        [Tooltip("Hard top speed (m/s): the engine stops pushing above this")]
        [Unit("m/s")] [SerializeField] private float maxForwardSpeed = 16f;
        [Unit("m/s")] [SerializeField] private float maxReverseSpeed = 6f;

        /// <summary>Hard top speed going forward (m/s).</summary>
        public float TopSpeed => maxForwardSpeed;

        /// <summary>Below this speed (m/s) power isn't divided by speed (avoids infinite force at a standstill).</summary>
        private const float MinPowerSpeed = 0.5f;

        /// <summary>Total drive force (N) for this step. Positive = forward.</summary>
        private float ComputeForce(float throttle, float forwardSpeed, float dt)
        {
            if (throttle > 0f && forwardSpeed < maxForwardSpeed)
                return throttle * AvailableForce(forwardSpeed, maxForce);

            if (throttle < 0f && forwardSpeed > -maxReverseSpeed)
                return throttle * AvailableForce(-forwardSpeed, reverseForce);

            return 0f;
        }

        /// <summary>Force from power at this speed, never more than the cap.</summary>
        private float AvailableForce(float speedInDriveDirection, float cap)
        {
            float speed = Mathf.Max(speedInDriveDirection, MinPowerSpeed);
            return Mathf.Min(cap, enginePower / speed);
        }

        private void SimulatePower(in VehicleControls controls, float dt)
        {
            // Braking cuts the power, so the brakes never fight the engine.
            float throttle = controls.Brake > 0f ? 0f : controls.Throttle;
            float force = ComputeForce(throttle, Vehicle.ForwardSpeed, dt);

            // A damaged front loses power; a wrecked vehicle has none.
            if (Vehicle.Damage != null) force *= Vehicle.Damage.EnginePower;

            int driven = 0;
            foreach (var wheel in Vehicle.Wheels)
                if (wheel.IsDriven) driven++;

            float perWheel = driven > 0 ? force / driven : 0f;
            foreach (var wheel in Vehicle.Wheels)
                wheel.DriveForce = wheel.IsDriven ? perWheel : 0f;
        }
    }
}
