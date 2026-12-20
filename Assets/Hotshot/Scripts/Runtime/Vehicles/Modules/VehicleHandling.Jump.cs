using Hotshot.Core;
using UnityEngine;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Jump (controls.Jump): hold to charge; the suspension squats as the charge builds over Charge Time. Let go
    /// to jump: a tap gives Tap Height of the full Jump Height, a full charge all of it. Charges only with at
    /// least half the wheels down; letting go in the air does nothing. The height is the same for any mass.
    /// </summary>
    public sealed partial class VehicleHandling
    {
        [Header("Jump")]
        [Tooltip("How high a full charge jumps (m).")]
        [Unit("m")][SerializeField, Min(0f)] private float jumpHeight = 1.5f;
        [Tooltip("How long holding Jump takes to fully charge (s). Ordinary vehicles: well under a second, so it " +
                 "feels instant. A vehicle built for jumping: longer, with a low Tap Height so the charge matters.")]
        [Unit("s")][SerializeField, Min(0.01f)] private float chargeTime = 0.25f;
        [Tooltip("Share of the full height a tap gives (no charge). 0.9: a tap is nearly all of it.")]
        [SerializeField, Range(0f, 1f)] private float tapHeight = 0.9f;
        [Tooltip("How far a full charge squats the suspension: share of each wheel's travel.")]
        [SerializeField, Range(0f, 1f)] private float squat = 0.8f;

        private float _charge;     // 0..1
        private bool _jumpWasHeld;

        /// <summary>SERVER: 0..1, how charged the jump is (for the HUD or audio later).</summary>
        public float JumpCharge => _charge;

        private void SimulateJump(in VehicleControls controls, float dt)
        {
            bool grounded = GroundedWheels() * 2 >= Vehicle.Wheels.Count;

            if (controls.Jump)
            {
                if (grounded) _charge = Mathf.Min(1f, _charge + dt / chargeTime);
            }
            else if (_jumpWasHeld)   // just let go
            {
                if (grounded && !Vehicle.IsStunned) Launch(_charge);   // stunned: nobody let go, the charge is lost
                _charge = 0f;
            }
            _jumpWasHeld = controls.Jump;

            foreach (var wheel in Vehicle.Wheels) wheel.Squat = _charge * squat;
        }

        private void Launch(float charge)
        {
            float height = jumpHeight * Mathf.Lerp(tapHeight, 1f, charge);
            float speed = Mathf.Sqrt(2f * Physics.gravity.magnitude * height);

            Rigidbody body = Vehicle.Body;
            Vector3 up = Vector3.Slerp(Vector3.up, Vehicle.transform.up, 0.5f).normalized;   // mostly world up
            float falling = Mathf.Min(0f, Vector3.Dot(body.linearVelocity, up));              // cancel any downward speed
            body.AddForce(up * (speed - falling), ForceMode.VelocityChange);
        }
    }
}