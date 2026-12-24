using KinematicCharacterController;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Vehicles;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// Puts this character in its vehicle seat. Runs on EVERY machine:
    /// each one places seated characters at the seat locally, so riders never jitter.
    ///
    /// Owner only: sends driver input and exit requests, keeps your aim relative to the seat (CharacterAim), and
    /// runs the third-person seat camera (PlayerCamera). Runs before both (execution order) so they use this
    /// frame's seat position.
    /// </summary>
    [RequireComponent(typeof(CharacterRoot))]
    public sealed partial class CharacterRiding : NetworkBehaviour
    {
        [Tooltip("Driver input sends per second")]
        [Unit("Hz")][SerializeField] private float inputSendRate = 20f;
        [Tooltip("Driver: two brake presses this close together (s) park the vehicle, or release park.")]
        [Unit("s")][SerializeField, Min(0.05f)] private float parkDoubleTapTime = 0.3f;

        private CharacterRoot _player;
        private KinematicCharacterMotor _motor;
        private CharacterMovement _movement;
        private Collider _capsule;
        private CharacterAim _aim;          // owner: aim relative to the seat
        private ICharacterView _camera;  // a person's: the seat camera (null for an NPC)

        private VehicleSeating _vehicle;
        private Vehicle _vehicleState;      // its synced state (VehicleNetState.Airborne)
        private Rigidbody _vehicleBody;
        private VehicleSeat _seat;

        // Owner: latest driver input, sent at inputSendRate
        private float _throttle, _steer;
        private bool _brake;
        private bool _drift;            // arcade drift button held
        private bool _warnedDriftAngles;
        private float _lastBrakeTap = float.NegativeInfinity;
        private bool _freeLook;         // camera steering ignores the camera while held...
        private float _heldYaw;         // ...and holds this heading: the vehicle's when it was pressed
        private float _nextSendTime;
        private bool _jump, _jumpSinceSend;   // held now; pressed at all since the last send
        private bool _boost, _boostSinceSend; // held now; pressed at all since the last send

        private const float TravelSmoothing = 10f;     // how quickly the measured travel follows changes (per second)
        private const float MinTravelSpeed = 2f;       // m/s: slower than this, free look holds the nose's heading instead

        private Vector3 _lastVehiclePosition;
        private Vector3 _travel;        // owner: the vehicle's flat velocity, measured from its movement (a client's body reads zero)

        public VehicleSeat CurrentSeat => _seat;
        public bool IsSeated => _seat != null;
        public bool IsDriving => Mode == CharacterMode.Driver;

        /// <summary>What the character is doing, from the seat it's in. Works on every machine.</summary>
        public CharacterMode Mode =>
            _seat == null ? CharacterMode.OnFoot :
            _seat.Role == VehicleSeat.SeatRole.Driver ? CharacterMode.Driver :
            CharacterMode.Passenger;

        private void Awake()
        {
            _player = GetComponent<CharacterRoot>();
            _motor = GetComponent<KinematicCharacterMotor>();
            _movement = GetComponent<CharacterMovement>();
            _capsule = GetComponent<CapsuleCollider>();
            _aim = GetComponent<CharacterAim>();
            _camera = GetComponent<ICharacterView>();
        }

        // ============================================================
        // OWNER INPUT API (called by CharacterControl)
        // ============================================================

        /// <summary>
        /// The driver's input this frame (DriveIntent): sent to the vehicle at 20 Hz. Brake double-tap parks;
        /// FreeLook held keeps the heading the vehicle had when pressed, so the driver can look around.
        /// </summary>
        public void SetDriverInput(in DriveIntent drive)
        {
            _throttle = Mathf.Clamp(drive.Throttle, -1f, 1f);
            _steer = Mathf.Clamp(drive.Steer, -1f, 1f);
            // Double-tap brake = park / unpark. Counted on press, not hold.
            if (drive.Brake && !_brake && IsOwner && IsDriving)
            {
                float now = Time.unscaledTime;
                if (now - _lastBrakeTap <= parkDoubleTapTime)
                {
                    ToggleParkServerRpc();
                    _lastBrakeTap = float.NegativeInfinity;   // a third tap starts a new pair
                }
                else _lastBrakeTap = now;
            }

            _brake = drive.Brake;
            _drift = drive.Drift;

            _boost = drive.Boost;
            _boostSinceSend |= drive.Boost;       // a tap between two sends still fires a burst
            _jump = drive.Jump;
            _jumpSinceSend |= drive.Jump;         // a tap between two sends still goes out once

            if (drive.FreeLook && !_freeLook && _seat != null)
                _heldYaw = TravelYaw();
            _freeLook = drive.FreeLook;
        }

        public void RequestExit()
        {
            if (IsOwner && IsSeated)
                ExitServerRpc();
        }

        /// <summary>Driver only: headlights on/off.</summary>
        public void RequestToggleHeadlights()
        {
            if (IsOwner && IsDriving)
                ToggleHeadlightsServerRpc();
        }

        // ============================================================
        // PER-FRAME
        // ============================================================

        private void Update()
        {
            if (!IsOwner || !IsDriving) return;
            TrackTravel();

            // Sent continuously (not on change) so a lost packet can't leave the throttle stuck.
            if (Time.unscaledTime >= _nextSendTime)
            {
                _nextSendTime = Time.unscaledTime + 1f / Mathf.Max(1f, inputSendRate);
                float steer = ComputeSteer(out float drift);
                DriverInputServerRpc(_throttle, steer, _brake, drift, _drift, _jump || _jumpSinceSend, _boost || _boostSinceSend);
                _jumpSinceSend = _boostSinceSend = false;
            }
        }

        /// <summary>
        /// Keys: A/D as given, and no automatic drift.
        /// Camera (Halo-style): steer toward where the camera looks, reversed when backing up so the rear swings toward the camera
        /// (not in the air, where S pitches the nose up and the turn should stay toward the camera).
        /// With the seat's Camera Drift on, swinging the camera well past full lock while driving forward also drifts (<paramref name="drift"/>, 0 to 1),
        /// until the vehicle has swung round to face it.
        /// </summary>
        private float ComputeSteer(out float drift)
        {
            drift = 0f;
            if (_seat.Steering == VehicleSeat.SteerMode.Keys || _aim == null)
                return _steer;

            /// Free look: steer back to the held heading instead (so it keeps straight), and never drift.
            float vehicleYaw = _seat.Vehicle.eulerAngles.y;
            float targetYaw = _freeLook ? _heldYaw : _aim.WorldYaw;
            float offset = Mathf.DeltaAngle(vehicleYaw, targetYaw);
            float steer = Mathf.Clamp(offset / Mathf.Max(1f, _seat.CameraSteerFullAngle), -1f, 1f);

            if (_seat.CameraDrift && _throttle > 0.01f && !_freeLook)
            {
                if (_seat.CameraDriftFullAngle > _seat.CameraDriftStartAngle)
                    drift = Mathf.InverseLerp(_seat.CameraDriftStartAngle, _seat.CameraDriftFullAngle, Mathf.Abs(offset));
                else if (!_warnedDriftAngles)
                {
                    _warnedDriftAngles = true;
                    Debug.LogError($"[CharacterRiding] Seat '{_seat.name}': Camera Drift Full Angle must be above Start Angle. Camera drift is off.", _seat);
                }
            }

            bool airborne = _vehicleState != null && _vehicleState.State.Airborne;
            return _throttle < -0.01f && !airborne ? -steer : steer;
        }

        /// <summary>Per-frame presentation. CharacterRoot calls this, in its frame order.</summary>
        internal void LateTick()
        {
            ResolveSeat();
            if (_seat == null) return;

            // Every machine: pin the character to the seat, eyes at the seat's height.
            transform.position = _seat.transform.position;
            if (_aim != null) _aim.SetEyeHeight(_seat.EyeHeight);

            // The controlling machine aims relative to the seat; a person's camera follows the seat's view.
            if (!IsOwner || _aim == null) return;
            bool view = _player.IsLocal && _camera != null;

            if (_seat.ThirdPerson)
            {
                // Halo-style: free world-space orbit around the vehicle.
                _aim.SetReference(null);
                if (view) _camera.SetThirdPerson(_seat.CameraFocusPoint, _seat.CameraDistance, _vehicleBody);   // speed effects added there
            }
            else
            {
                // First person: view is relative to the seat.
                if (view) _camera.ClearThirdPerson();
                _aim.SetReference(_seat.ViewReference, _seat.YawLimit);
            }
        }

        /// <summary>Reacts to the server's seat assignment (CharacterRoot) changing.</summary>
        private void ResolveSeat()
        {
            int index = _player.SeatIndex;
            VehicleSeating vehicle = _player.SeatVehicle;

            VehicleSeat seat = vehicle != null ? vehicle.GetSeat(index) : null;
            if (seat == _seat) return;

            VehicleSeat previous = _seat;
            _vehicle = vehicle;
            _vehicleBody = vehicle != null ? vehicle.GetComponent<Rigidbody>() : null;
            _vehicleState = vehicle != null ? vehicle.GetComponent<Vehicle>() : null;
            _seat = seat;

            if (seat != null)
                OnEnterSeat();
            else
                OnExitSeat(previous);
        }

        private void OnEnterSeat()
        {
            // Capsule off on every machine so it doesn't collide with the vehicle it's sitting in.
            // Motor off on the owner (it only ever runs there) so it stops moving us.
            if (_capsule != null) _capsule.enabled = false;
            if (IsOwner && _motor != null) _motor.enabled = false;
            if (IsOwner && _movement != null) _movement.ForgetPlatform();   // off the truck bed, into the seat
            _throttle = _steer = 0f;
            _brake = _freeLook = _drift = _jump = _jumpSinceSend = _boost = _boostSinceSend = false;

            // Third person starts behind the vehicle, looking slightly down.
            if (IsOwner && _aim != null && _seat.ThirdPerson)
                _aim.SetAngles(_seat.Vehicle.eulerAngles.y, 12f);
        }

        private void OnExitSeat(VehicleSeat previous)
        {
            if (IsOwner)
            {
                if (previous != null)
                {
                    if (_movement != null) _movement.ForgetPlatform();   // put at the exit point, not back on the deck
                    if (_motor != null) _motor.SetPosition(previous.ExitPoint.position);
                    else transform.position = previous.ExitPoint.position;
                }

                if (_camera != null) _camera.ClearThirdPerson();
                if (_aim != null) _aim.SetReference(null);
            }

            if (_capsule != null) _capsule.enabled = true;
            if (IsOwner && _motor != null) _motor.enabled = true;
            if (_aim != null) _aim.SetEyeHeight(null);   // standing eye height again
        }

        /// <summary>The vehicle's velocity, measured from how far it moved this frame and smoothed.</summary>
        private void TrackTravel()
        {
            Vector3 position = _seat.Vehicle.position;
            float dt = Time.deltaTime;
            if (dt > 0f)
            {
                Vector3 velocity = (position - _lastVehiclePosition) / dt;
                velocity.y = 0f;
                _travel = Vector3.Lerp(_travel, velocity, 1f - Mathf.Exp(-TravelSmoothing * dt));
            }
            _lastVehiclePosition = position;
        }

        /// <summary>
        /// The heading the vehicle is actually travelling along: in a drift that's where it's sliding,
        /// not where the nose points. Backing up, the nose faces the other way, so turn it round.
        /// Too slow to tell: just the nose.
        /// </summary>
        private float TravelYaw()
        {
            Transform vehicle = _seat.Vehicle;
            if (_travel.sqrMagnitude < MinTravelSpeed * MinTravelSpeed)
                return vehicle.eulerAngles.y;

            float yaw = Mathf.Atan2(_travel.x, _travel.z) * Mathf.Rad2Deg;
            return Vector3.Dot(_travel, vehicle.forward) < 0f ? yaw + 180f : yaw;
        }
    }
}