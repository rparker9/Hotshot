using Hotshot.Core;
using UnityEngine;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Air control: once every wheel has been off the ground for Air Delay (a jump, a ramp, a drop; bumps don't
    /// count), the driving keys turn the vehicle instead: W/S pitch the nose down/up, A/D turn it left/right.
    ///  - Held keys spin it at Air Turn Rate (eased in), so flips are possible.
    ///  - Any spin you're not holding fades (Air Steadiness), so a wobble off a ramp settles instead of tumbling.
    ///  - Levelling pulls the wheels back toward the ground (world up) on every axis you're not holding: roll
    ///    always (there's no roll key), pitch when you let go of W/S. 0 = never, 1 = lands flat almost by itself.
    /// Spin is set as a turn rate, not a force, so it feels the same for any mass. Server only, like all handling;
    /// VehicleNetState.Airborne tells every machine.
    /// </summary>
    public sealed partial class VehicleHandling
    {
        private const float AirResponse = 8f;    // 1/s: how quickly a held key reaches Air Turn Rate
        private const float MaxLevelRate = 4f;   // rad/s of righting per radian of tilt, at Levelling 1

        [Header("Air Control")]
        [Tooltip("How fast W/S pitch and A/D turn the vehicle in the air (°/s). 0 = no air control. " +
                 "Capped by the Vehicle's Max Angular Velocity.")]
        [Unit("°/s")][SerializeField, Min(0f)] private float airTurnRate = 120f;
        [Tooltip("How quickly spin you're not holding fades in the air (1/s). Higher settles faster; 0 tumbles on.")]
        [Unit("1/s")][SerializeField, Min(0f)] private float airSteadiness = 4f;
        [Tooltip("How strongly it rights itself in the air, wheels toward the ground, on the axes you're not " +
                 "holding. 0 = never (fly it yourself), 1 = lands flat almost by itself.")]
        [SerializeField, Range(0f, 1f)] private float levelling = 0.5f;
        [Tooltip("How long every wheel must be off the ground before air control starts (s), so bumps don't count.")]
        [Unit("s")][SerializeField, Min(0f)] private float airDelay = 0.1f;

        private float _airTime;   // s with no wheel touching

        /// <summary>SERVER: every wheel has been off the ground for Air Delay; the keys are turning it.</summary>
        public bool IsAirborne => _airTime >= airDelay;

        private void SimulateAir(in VehicleControls controls, ref VehicleNetState state, float dt)
        {
            _airTime = GroundedWheels() > 0 ? 0f : _airTime + dt;
            state.Airborne = IsAirborne;   // the driver's machine stops reversing camera steer (CharacterRiding)
            if (!IsAirborne || Vehicle.IsStunned) return;   // stunned: it tumbles on, with nothing righting it

            Rigidbody body = Vehicle.Body;
            Transform frame = Vehicle.transform;

            // Spin in the vehicle's own axes: x pitch (+ = nose down), y yaw (+ = right), z roll.
            Vector3 spin = frame.InverseTransformDirection(body.angularVelocity);

            // Levelling: the spin that would turn its up back toward world up, in its own axes.
            Vector3 tilt = Vector3.Cross(frame.up, Vector3.up);   // axis × sin(tilt angle)
            Vector3 level = frame.InverseTransformDirection(tilt) * (levelling * MaxLevelRate);

            float rate = airTurnRate * Mathf.Deg2Rad;
            bool pitching = Mathf.Abs(controls.Throttle) > 0.05f;
            bool turning = Mathf.Abs(controls.Steer) > 0.05f;

            spin.x = pitching ? Toward(spin.x, controls.Throttle * rate, AirResponse, dt)
                              : Toward(spin.x, level.x, airSteadiness, dt);
            spin.y = turning ? Toward(spin.y, controls.Steer * rate, AirResponse, dt)
                             : Toward(spin.y, 0f, airSteadiness, dt);   // turning doesn't tilt: nothing to level
            spin.z = Toward(spin.z, level.z, airSteadiness, dt);        // no roll key

            body.angularVelocity = frame.TransformDirection(spin);
        }

        /// <summary>From current toward target at this rate (1/s), the same at any frame rate.</summary>
        private static float Toward(float current, float target, float rate, float dt) =>
            Mathf.Lerp(current, target, 1f - Mathf.Exp(-rate * dt));
    }
}
