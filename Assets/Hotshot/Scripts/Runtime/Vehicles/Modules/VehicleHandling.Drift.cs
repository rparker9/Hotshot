using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Drift: the drift button (controls.Drift), exaggerated-real powerslides on one button.
    ///
    /// Hold the button while steering left or right at speed and the drift commits to that side:
    ///   - the rear tyres break loose (Rear Grip) and the tail swings out. The spin builds up over time
    ///     (Yaw Response) instead of snapping, so the entry has weight;
    ///   - the direction of travel is dragged round after the nose, lagging behind it. Speed bleeds off
    ///     in proportion to how sideways you are (Slide Drag), so a clean, shallow drift is cheap and
    ///     a messy, sideways one costs speed;
    ///   - steering into the turn tightens it and steering out of it (countersteering) widens it, but it
    ///     can't flip to the other side.
    /// Let go and the tyres regain grip over Grip Return Time. If you're still sideways, that grip catches the
    /// truck and scrubs speed. Hold a drift long enough and it pays out a small exit shove (Exit Drive).
    ///
    /// The tyres stay in the simulation throughout (reduced grip, not zero), so skids, scrub and body roll still
    /// come from the wheels. The drift only adds the yaw and the travel-direction assist. The handbrake is separate.
    /// Rear wheels are the ones with "Slides On Handbrake" ticked.
    /// </summary>
    public sealed partial class VehicleHandling
    {
        [Header("Drift: starting")]
        [Tooltip("Slowest forward speed (m/s) a drift can start at.")]
        [Unit("m/s")][SerializeField] private float driftMinSpeed = 8f;

        [Tooltip("How far the steering must be pushed (0 to 1), with the button held, to pick a side.")]
        [Range(0.05f, 1f)][SerializeField] private float driftSideThreshold = 0.25f;

        [Header("Drift: grip while drifting")]
        [Tooltip("Sideways grip left on the rear wheels (0 to 1). Lower = looser tail.")]
        [Range(0f, 1f)][SerializeField] private float rearGrip = 0.15f;

        [Tooltip("Sideways grip left on the front wheels (0 to 1). Higher = the front bites and pulls the truck round, but scrubs more speed.")]
        [Range(0f, 1f)][SerializeField] private float frontGrip = 0.35f;

        [Tooltip("Seconds for the tyres to break loose when a drift starts.")]
        [Unit("s")][SerializeField] private float gripOutTime = 0.15f;

        [Tooltip("Seconds for full grip to come back after a drift. Short = a sharp snap as it catches; long = it settles.")]
        [Unit("s")][SerializeField] private float gripReturnTime = 0.4f;

        [Header("Drift: turning")]
        [Tooltip("Turn rate (degrees per second) when steering fully into the drift: the tightest line.")]
        [Unit("°/s")][SerializeField] private float tightTurnRate = 85f;

        [Tooltip("Turn rate (degrees per second) when countersteering fully: the widest line. No steering is halfway.")]
        [Unit("°/s")][SerializeField] private float wideTurnRate = 30f;

        [Tooltip("How fast the spin can build or change (degrees per second, per second). Lower = heavier, slower swing-out and catch.")]
        [Unit("°/s²")][SerializeField] private float yawResponse = 240f;

        [Header("Drift: travel")]
        [Tooltip("The angle (degrees) the direction of travel settles at behind the nose: how sideways a steady drift looks.")]
        [Unit("°")][SerializeField] private float driftSlipAngle = 30f;

        [Tooltip("How hard travel is dragged toward that line: degrees per second, per degree it's off. Lower = more slide and lag.")]
        [Unit("1/s")][SerializeField] private float followGain = 3f;

        [Tooltip("Cap on how fast (degrees per second) travel can swing round.")]
        [Unit("°/s")][SerializeField] private float maxFollowRate = 110f;

        [Tooltip("Speed lost per second while fully sideways, as a fraction (0.2 = 20%/s at 90°). Scales with how sideways you are, " +
                 "so a 30° drift loses half of this. The engine keeps pulling against it.")]
        [Range(0f, 1f)][SerializeField] private float driftSlideDrag = 0.2f;

        [Header("Drift: ending")]
        [Tooltip("A drift ends below this forward speed (m/s).")]
        [Unit("m/s")][SerializeField] private float driftEndSpeed = 5f;

        [Tooltip("Braking at least this hard (0 to 1) ends the drift.")]
        [Range(0f, 1f)][SerializeField] private float driftBrakeEnds = 0.5f;

        [Header("Drift: exit drive")]
        [Tooltip("Drift at least this long (seconds) for the exit shove when you let go.")]
        [Unit("s")][SerializeField] private float exitDriveAfter = 1.2f;

        [Tooltip("Speed added (m/s) by the exit shove, fed in over Exit Drive Time. 0 = none.")]
        [Unit("m/s")][SerializeField] private float exitDriveSpeed = 2f;

        [Tooltip("Seconds the exit shove is spread over, so it pushes rather than kicks.")]
        [Unit("s")][SerializeField] private float exitDriveTime = 0.5f;

        /// <summary>Server: -1 drifting left, 1 drifting right, 0 not drifting.</summary>
        public int DriftDirection => _dir;

        /// <summary>Server: seconds into the current drift (0 when not drifting).</summary>
        public float DriftTime => _dir != 0 ? _time : 0f;

        /// <summary>Server: 0..1, how far the tyres' grip is reduced right now (rises into a drift, falls after).</summary>
        public float Looseness => _loose;

        private int _dir;               // -1 left, 1 right, 0 none
        private float _time;            // seconds into the drift
        private float _loose;           // 0 = full grip, 1 = drift grip
        private float _driveLeft;       // exit shove still to give (m/s)
        private bool _needsRelease;     // a drift ended with the button held: let go before the next one

        private bool _checkedSetup;

        // Wheels are still being collected while modules bind, so check on the first step instead.
        private void CheckSetup()
        {
            _checkedSetup = true;
            bool anyRear = false;
            foreach (var wheel in Vehicle.Wheels)
                anyRear |= wheel.SlidesOnHandbrake;
            if (!anyRear)
                Debug.LogError($"[VehicleHandling] '{Vehicle.name}': no wheel has 'Slides On Handbrake' ticked, so no wheel counts as a rear wheel. " +
                               "Tick it on the rear wheels.", this);
        }

        private void SimulateDrift(in VehicleControls controls, float dt)
        {
            if (!_checkedSetup) CheckSetup();

            Rigidbody rb = Vehicle.Body;
            Vector3 up = Vehicle.transform.up;
            float forwardSpeed = Vehicle.ForwardSpeed;
            bool onGround = GroundedWheels() >= 2;

            if (!controls.Drift) _needsRelease = false;

            // ---- Start / end ----
            if (_dir == 0)
            {
                if (controls.Drift && !_needsRelease && onGround
                    && forwardSpeed >= driftMinSpeed
                    && controls.Brake < driftBrakeEnds
                    && Mathf.Abs(controls.Steer) >= driftSideThreshold)
                {
                    _dir = controls.Steer > 0f ? 1 : -1;
                    _time = 0f;
                    _driveLeft = 0f;
                }
            }
            else
            {
                bool braking = controls.Brake >= driftBrakeEnds;
                bool tooSlow = forwardSpeed < driftEndSpeed;
                if (!controls.Drift || braking || tooSlow)
                {
                    if (!braking && !tooSlow && _time >= exitDriveAfter)
                        _driveLeft = exitDriveSpeed;
                    if (controls.Drift) _needsRelease = true;
                    _dir = 0;
                }
            }

            // ---- Grip ----
            if (_dir != 0)
                _loose = gripOutTime > 0f ? Mathf.MoveTowards(_loose, 1f, dt / gripOutTime) : 1f;
            else
                _loose = gripReturnTime > 0f ? Mathf.MoveTowards(_loose, 0f, dt / gripReturnTime) : 0f;

            foreach (var wheel in Vehicle.Wheels)
                wheel.SideGripScale = Mathf.Lerp(1f, wheel.SlidesOnHandbrake ? rearGrip : frontGrip, _loose);

            // ---- Drifting: spin and travel ----
            if (_dir != 0)
            {
                _time += dt;
                if (onGround)
                {
                    // Steering into the turn (+1) tightens it, countersteering (-1) widens it.
                    float into = Mathf.Clamp(controls.Steer * _dir, -1f, 1f);
                    float targetRate = Mathf.Lerp(wideTurnRate, tightTurnRate, (into + 1f) * 0.5f) * _dir;
                    BlendYawRate(rb, up, targetRate, yawResponse, dt);

                    // Travel is dragged toward a line driftSlipAngle behind the nose, on the outside of the turn.
                    Vector3 line = Quaternion.AngleAxis(-_dir * driftSlipAngle, up) * PlanarForward(up);
                    FollowLine(rb, up, line, dt);
                }
            }

            // ---- Sliding costs speed, in or out of a drift, while the tyres are loose ----
            if (_loose > 0f && onGround)
                SlideDrag(rb, up, driftSlideDrag * _loose, dt);

            // ---- Exit shove, spread out ----
            if (_driveLeft > 0f && onGround)
            {
                float step = exitDriveTime > 0f ? Mathf.Min(_driveLeft, exitDriveSpeed * dt / exitDriveTime) : _driveLeft;
                rb.AddForce(PlanarForward(up) * step, ForceMode.VelocityChange);
                _driveLeft -= step;
            }
        }

        // ============================================================
        // HELPERS
        // ============================================================

        private int GroundedWheels()
        {
            int count = 0;
            foreach (var wheel in Vehicle.Wheels)
                if (wheel.IsGrounded) count++;
            return count;
        }

        private Vector3 PlanarForward(Vector3 up) =>
            Vector3.ProjectOnPlane(Vehicle.transform.forward, up).normalized;

        /// <summary>Move the spin around up toward a target (degrees per second), changing it by at most response°/s² . Roll and pitch untouched.</summary>
        private static void BlendYawRate(Rigidbody rb, Vector3 up, float targetDegPerSec, float responseDegPerSec2, float dt)
        {
            Vector3 spin = rb.angularVelocity;
            float yaw = Vector3.Dot(spin, up);
            float next = Mathf.MoveTowards(yaw, targetDegPerSec * Mathf.Deg2Rad, responseDegPerSec2 * Mathf.Deg2Rad * dt);
            rb.angularVelocity = spin + up * (next - yaw);
        }

        /// <summary>Swing the flat velocity toward a line, faster the further off it is (capped). Keeps its speed; SlideDrag does the cost.</summary>
        private void FollowLine(Rigidbody rb, Vector3 up, Vector3 line, float dt)
        {
            Vector3 velocity = rb.linearVelocity;
            Vector3 flat = Vector3.ProjectOnPlane(velocity, up);
            float speed = flat.magnitude;
            if (speed < 0.5f) return;

            float off = Vector3.Angle(flat, line);
            float rate = Mathf.Min(off * followGain, maxFollowRate);
            Vector3 turned = Vector3.RotateTowards(flat / speed, line, rate * Mathf.Deg2Rad * dt, 0f);
            rb.linearVelocity = turned * speed + (velocity - flat);
        }

        /// <summary>Bleed flat speed in proportion to how sideways the vehicle is travelling.</summary>
        private void SlideDrag(Rigidbody rb, Vector3 up, float dragPerSecond, float dt)
        {
            Vector3 velocity = rb.linearVelocity;
            Vector3 flat = Vector3.ProjectOnPlane(velocity, up);
            float speed = flat.magnitude;
            if (speed < 0.5f) return;

            float sideways = Mathf.Abs(Vector3.Dot(flat / speed, Vector3.Cross(up, PlanarForward(up))));   // sin(slip)
            float keep = 1f - Mathf.Clamp01(dragPerSecond * sideways * dt);
            rb.linearVelocity = flat * keep + (velocity - flat);
        }
    }
}
