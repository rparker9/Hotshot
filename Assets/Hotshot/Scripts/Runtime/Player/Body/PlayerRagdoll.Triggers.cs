using KinematicCharacterController;
using UnityEngine;
using Hotshot.Core;
using Hotshot.Vehicles;

namespace Hotshot.Player
{
    /// <summary>
    /// What knocks the player down. The owner checks every physics step while up:
    ///   - hit by a vehicle moving faster than Vehicle Hit Speed toward us (its speed comes from its synced
    ///     state, so every machine agrees how hard it was): launched with most of its velocity, pushed away and up;
    ///   - thrown from a deck: the truck we're riding loses Throw Speed Drop within Throw Window (a hard crash):
    ///     we keep the speed it had, feet held back;
    ///   - a landing faster than Fall Speed.
    /// Each ends in OwnerKnockDown(launch, impact point, push). Anything else can call it too (explosions, later).
    /// </summary>
    public sealed partial class PlayerRagdoll
    {
        [Header("Knocked down: hit by a vehicle")]
        [Tooltip("A vehicle moving at least this fast (m/s) where it touches you knocks you down.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float vehicleHitSpeed = 6f;
        [Tooltip("Share of the vehicle's velocity you're launched with.")]
        [SerializeField, Range(0f, 2f)] private float hitCarry = 0.9f;
        [Tooltip("Extra push away from the vehicle (m/s).")]
        [Unit("m/s")][SerializeField, Min(0f)] private float hitPushAway = 3f;
        [Tooltip("Upward pop (m/s), plus Hit Lift Per Speed for every m/s of the vehicle.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float hitLift = 2f;
        [SerializeField, Min(0f)] private float hitLiftPerSpeed = 0.15f;
        [Tooltip("How far (m) outside your capsule a vehicle counts as touching you.")]
        [Unit("m")][SerializeField, Min(0f)] private float hitReach = 0.3f;

        [Header("Knocked down: thrown from a deck")]
        [Tooltip("The truck you're riding losing this much speed (m/s)...")]
        [Unit("m/s")][SerializeField, Min(0.1f)] private float throwSpeedDrop = 6f;
        [Tooltip("...within this many seconds throws you off.")]
        [Unit("s")][SerializeField, Min(0.02f)] private float throwWindow = 0.3f;
        [Tooltip("Upward pop (m/s) when thrown.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float throwLift = 1.5f;

        [Header("Knocked down: falls")]
        [Tooltip("Landing faster than this (m/s) knocks you down. 14 m/s is a fall of about 10 m.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float fallSpeed = 14f;

        private bool _pendingFall;         // a hard landing, knocked down on the next physics step
        private Vector3 _pendingLaunch;
        private int _vehicleMask;          // the Vehicle layer (0 = missing: no vehicle hits, and an error)

        /// <summary>Awake: the layers the triggers need.</summary>
        private void InitTriggers()
        {
            _vehicleMask = LayerMask.GetMask("Vehicle");
            if (_vehicleMask == 0)
                Debug.LogError($"[PlayerRagdoll] {name}: there's no 'Vehicle' layer, so vehicles can't knock you down.", this);
        }

        /// <summary>OWNER, every physics step while up.</summary>
        private void CheckTriggers()
        {
            if (_pendingFall)
            {
                _pendingFall = false;
                OwnerKnockDown(_pendingLaunch, transform.position, Vector3.zero);   // feet first, no push
                return;
            }
            if (_player.Movement == null || !_player.Movement.IsActive || _player.IsSeated) return;
            CheckVehicleHit();
            if (_phase == Phase.Up) CheckThrownFromDeck();
        }

        private static readonly Collider[] Overlaps = new Collider[16];

        /// <summary>A vehicle (not the one we stand on) touching us, moving fast toward us.</summary>
        private void CheckVehicleHit()
        {
            KinematicCharacterMotor motor = _player.Motor;
            if (motor == null || motor.Capsule == null) return;

            Vector3 up = Vector3.up;
            Vector3 pos = motor.TransientPosition;
            float radius = motor.Capsule.radius + hitReach;
            Vector3 bottom = pos + up * motor.Capsule.radius;
            Vector3 top = pos + up * Mathf.Max(motor.Capsule.radius, motor.Capsule.height - motor.Capsule.radius);
            if (_vehicleMask == 0) return;

            int count = Physics.OverlapCapsuleNonAlloc(bottom, top, radius, Overlaps, _vehicleMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Rigidbody body = Overlaps[i].attachedRigidbody;
                if (body == null || body == _player.Movement.Platform) continue;
                Vehicle vehicle = body.GetComponent<Vehicle>();
                if (vehicle == null) continue;

                Vector3 vehicleVel = VehicleVelocityAt(vehicle, pos);
                float speed = vehicleVel.magnitude;
                if (speed < vehicleHitSpeed) continue;

                // Away from the vehicle, flat; inside it, the way it's going.
                Vector3 away = pos - Overlaps[i].ClosestPoint(pos);
                away.y = 0f;
                if (away.sqrMagnitude < 1e-4f) away = Vector3.ProjectOnPlane(vehicleVel, up);
                away.Normalize();

                // Only if it's coming at us (not us walking into a fast truck's side as it passes away).
                if (Vector3.Dot(vehicleVel - motor.BaseVelocity, away) < vehicleHitSpeed * 0.5f) continue;

                Vector3 launch = vehicleVel * hitCarry + away * hitPushAway + up * (hitLift + speed * hitLiftPerSpeed);
                // Pushed where the vehicle touches us, the way it's going.
                OwnerKnockDown(launch, Overlaps[i].ClosestPoint(pos + up * motor.Capsule.height * 0.5f), vehicleVel);
                return;
            }
        }

        // Thrown from a deck: the platform's speed, from its synced state, and its recent peak
        private Vector3 _deckPeakVelocity;
        private float _deckPeakTime;
        private Rigidbody _deckWatched;

        /// <summary>The truck we're riding lost Throw Speed Drop within Throw Window: keep the speed it had.</summary>
        private void CheckThrownFromDeck()
        {
            Rigidbody platform = _player.Movement.Platform;
            Vehicle vehicle = platform != null ? platform.GetComponent<Vehicle>() : null;
            if (vehicle == null)
            {
                _deckWatched = null;
                return;
            }

            Vector3 velocity = vehicle.transform.forward * vehicle.State.ForwardSpeed;
            float now = Time.time;
            if (platform != _deckWatched || velocity.magnitude >= _deckPeakVelocity.magnitude || now - _deckPeakTime > throwWindow)
            {
                _deckWatched = platform;
                _deckPeakVelocity = velocity;
                _deckPeakTime = now;
                return;
            }

            if (_deckPeakVelocity.magnitude - velocity.magnitude >= throwSpeedDrop)
                // The truck stopped under our feet: they're held back, the rest carries on (pitches forward).
                OwnerKnockDown(_deckPeakVelocity + _player.Motor.BaseVelocity + Vector3.up * throwLift,
                               transform.position, velocity - _deckPeakVelocity);
        }

        /// <summary>From PlayerMovement: we landed falling this fast (m/s).</summary>
        private void OnLanded(float speed)
        {
            // This arrives in the middle of the controller's own update: switching it off there isn't safe.
            if (_phase == Phase.Up && speed >= fallSpeed && !_player.IsSeated)
            {
                _pendingFall = true;
                _pendingLaunch = _player.Motor.BaseVelocity;
            }
        }

        /// <summary>A vehicle's velocity at a point, from its synced speed and turn rate (the same on every machine).</summary>
        private static Vector3 VehicleVelocityAt(Vehicle vehicle, Vector3 point)
        {
            VehicleNetState state = vehicle.State;
            Transform t = vehicle.transform;
            Vector3 spin = Vector3.up * (state.YawRate * Mathf.Deg2Rad);
            Vector3 offset = point - t.position;
            offset.y = 0f;
            return t.forward * state.ForwardSpeed + Vector3.Cross(spin, offset);
        }
    }
}
