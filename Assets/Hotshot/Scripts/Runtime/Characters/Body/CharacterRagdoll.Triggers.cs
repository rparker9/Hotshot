using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.Vehicles;

namespace Hotshot.Characters
{
    /// <summary>
    /// What knocks the character down. The SERVER decides (it simulates the vehicles and the ragdoll), checking
    /// every physics step while the character is up:
    ///   - hit by a vehicle moving faster than Vehicle Hit Speed toward them: launched with most of its velocity,
    ///     pushed away and up;
    ///   - thrown from a deck: the truck they're riding loses Throw Speed Drop within Throw Window (a hard crash):
    ///     they keep the speed it had, feet held back;
    ///   - a landing faster than Fall Speed: only the owner's controller knows, so the owner reports it
    ///     (RequestLandingRpc) and the server knocks them down. Softer landings that still hurt are reported too;
    ///   - thrown into a wall or ceiling faster than Wall Hit Speed, reported the same way (RequestWallHitRpc).
    /// Damage from all of these, and from limp impacts and crashes, is in CharacterRagdoll.Impacts.cs.
    /// The server checks against the real vehicle and the character as it shows them, so the hit happens where the
    /// host sees it. Each ends in ServerKnockDown(launch, impact point, push).
    /// </summary>
    public sealed partial class CharacterRagdoll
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

        private bool _pendingLanding;      // owner, host only: a landing that hurts, handled on the next physics step
        private Vector3 _pendingLaunch;
        private float _pendingLandingSpeed;
        private bool _pendingWall;
        private Vector3 _pendingWallVelocity, _pendingWallNormal;
        private int _vehicleMask;          // the Vehicle layer (0 = missing: no vehicle hits, and an error)

        // Server: the character's velocity as we see it (the owner's controller isn't running here)
        private Vector3 _lastRootPos;
        private Vector3 _rootVelocity;
        private bool _hasRootPos;

        /// <summary>Awake: the layers the triggers need.</summary>
        private void InitTriggers()
        {
            _vehicleMask = LayerMask.GetMask("Vehicle");
            if (_vehicleMask == 0)
                Debug.LogError($"[CharacterRagdoll] {name}: there's no 'Vehicle' layer, so vehicles can't knock you down.", this);
        }

        /// <summary>SERVER, every physics step while up.</summary>
        private void ServerCheckTriggers(float dt)
        {
            TrackVelocity(dt);

            if (_pendingLanding)
            {
                _pendingLanding = false;
                ServerLanded(_pendingLaunch, _pendingLandingSpeed);
                if (_phase != Phase.Up) return;
            }
            if (_pendingWall)
            {
                _pendingWall = false;
                ServerHitWall(_pendingWallVelocity, _pendingWallNormal);
                if (_phase != Phase.Up) return;
            }
            ServerStaggerFromShots();       // CharacterRagdoll.Shots.cs
            if (_player.IsSeated)
            {
                ServerCheckSeatedCrash();   // CharacterRagdoll.Impacts.cs
                return;
            }
            _seatWatched = null;
            if (IsOwner && (_player.Movement == null || !_player.Movement.IsActive)) return;
            CheckVehicleHit();
            if (_phase == Phase.Up) CheckThrownFromDeck();
        }

        /// <summary>
        /// The character's velocity: the controller's on a server-owned character (the host's player, an NPC), else from how the root moved (smoothed;
        /// it's only used to tell a truck hitting us from us walking into it, and to add our own speed when thrown).
        /// </summary>
        private void TrackVelocity(float dt)
        {
            if (IsOwner && _player.Motor != null)
            {
                _rootVelocity = _player.Motor.BaseVelocity;
                return;
            }
            Vector3 pos = transform.position;
            if (_hasRootPos && dt > 0f)
                _rootVelocity = Vector3.Lerp(_rootVelocity, (pos - _lastRootPos) / dt, 0.5f);
            _lastRootPos = pos;
            _hasRootPos = true;
        }

        /// <summary>Where the character's feet are: the controller's own position if server-owned, else the root.</summary>
        private Vector3 FeetPosition => IsOwner && _player.Motor != null ? _player.Motor.TransientPosition : transform.position;

        /// <summary>The vehicle the character stands on: the controller's platform if server-owned, else the synced deck.</summary>
        private Rigidbody StandingOn => IsOwner ? _player.Movement.Platform : _player.Movement.SyncedDeck;

        private static readonly Collider[] Overlaps = new Collider[16];

        /// <summary>A vehicle (not the one we stand on) touching us, moving fast toward us.</summary>
        private void CheckVehicleHit()
        {
            CapsuleCollider capsule = _player.Motor != null ? _player.Motor.Capsule : null;
            if (capsule == null || _vehicleMask == 0) return;

            Vector3 up = Vector3.up;
            Vector3 pos = FeetPosition;
            float radius = capsule.radius + hitReach;
            Vector3 bottom = pos + up * capsule.radius;
            Vector3 top = pos + up * Mathf.Max(capsule.radius, capsule.height - capsule.radius);
            Rigidbody standingOn = StandingOn;

            int count = Physics.OverlapCapsuleNonAlloc(bottom, top, radius, Overlaps, _vehicleMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Rigidbody body = Overlaps[i].attachedRigidbody;
                if (body == null || body == standingOn) continue;
                if (body.GetComponent<Vehicle>() == null) continue;

                // The real vehicle (simulated here): its velocity where it touches us, spin included.
                Vector3 vehicleVel = body.GetPointVelocity(pos + up * capsule.height * 0.5f);
                float speed = vehicleVel.magnitude;
                if (speed < vehicleHitSpeed) continue;

                // Away from the vehicle, flat; inside it, the way it's going.
                Vector3 away = pos - Overlaps[i].ClosestPoint(pos);
                away.y = 0f;
                if (away.sqrMagnitude < 1e-4f) away = Vector3.ProjectOnPlane(vehicleVel, up);
                away.Normalize();

                // Only if it's coming at us (not us walking into a fast truck's side as it passes away).
                if (Vector3.Dot(vehicleVel - _rootVelocity, away) < vehicleHitSpeed * 0.5f) continue;

                Vector3 launch = vehicleVel * hitCarry + away * hitPushAway + up * (hitLift + speed * hitLiftPerSpeed);
                // Pushed where the vehicle touches us, the way it's going.
                Vector3 point = Overlaps[i].ClosestPoint(pos + up * capsule.height * 0.5f);
                ServerKnockDown(launch, point, vehicleVel);
                ServerVehicleHitDamage(speed, point, vehicleVel);   // after: going down from it keeps the launch
                return;
            }
        }

        // Thrown from a deck: the platform's velocity and its recent peak
        private Vector3 _deckPeakVelocity;
        private float _deckPeakTime;
        private Rigidbody _deckWatched;

        /// <summary>The truck we're riding lost Throw Speed Drop within Throw Window: keep the speed it had.</summary>
        private void CheckThrownFromDeck()
        {
            Rigidbody platform = StandingOn;
            if (platform == null || platform.GetComponent<Vehicle>() == null)
            {
                _deckWatched = null;
                return;
            }

            Vector3 velocity = platform.linearVelocity;   // the real vehicle, simulated here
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
                ServerKnockDown(_deckPeakVelocity + Vector3.up * throwLift, FeetPosition, velocity - _deckPeakVelocity);
        }

        // ---- Hard landings and walls (only the owner's controller knows) ----

        private void ListenToMovement(bool on)
        {
            _player.Movement.Landed -= OnLanded;
            _player.Movement.HitWall -= OnHitWall;
            if (!on) return;
            _player.Movement.Landed += OnLanded;
            _player.Movement.HitWall += OnHitWall;
        }

        /// <summary>OWNER, from CharacterMovement: going this fast, we hit a wall or ceiling facing this way.</summary>
        private void OnHitWall(Vector3 velocity, Vector3 normal)
        {
            if (_phase != Phase.Up || _player.IsSeated || -Vector3.Dot(velocity, normal) < wallHitSpeed) return;
            if (IsServer)
            {
                if (_pendingWall) return;    // a second wall in the same step: the first took the speed
                _pendingWall = true;         // on the next physics step, as for landings below
                _pendingWallVelocity = velocity;
                _pendingWallNormal = normal;
            }
            else
            {
                RequestWallHitRpc(velocity, normal);
            }
        }

        /// <summary>SERVER: the owner hit a wall hard.</summary>
        [Rpc(SendTo.Server)]
        private void RequestWallHitRpc(Vector3 velocity, Vector3 normal, RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
            if (!(velocity.sqrMagnitude < 10000f) || !(normal.sqrMagnitude > 0.9f && normal.sqrMagnitude < 1.1f)) return;   // over 100 m/s, or NaN
            ServerHitWall(velocity, normal);
        }

        /// <summary>SERVER: down, sliding on along the wall with a little bounce off it, then the damage.</summary>
        private void ServerHitWall(Vector3 velocity, Vector3 normal)
        {
            const float Bounce = 0.15f;       // of the speed into the wall
            const float HalfWidth = 0.3f;     // m, about: from the middle to where it hit
            float speed = -Vector3.Dot(velocity, normal);
            if (_phase != Phase.Up || _player.IsSeated || speed < wallHitSpeed) return;
            ServerKnockDown(velocity + normal * (speed * (1f + Bounce)), Center - normal * HalfWidth, normal * speed);
            ServerWallDamage(speed, normal);   // CharacterRagdoll.Impacts.cs
        }


        /// <summary>OWNER, from CharacterMovement: we landed falling this fast (m/s). Reported if it hurts or knocks down.</summary>
        private void OnLanded(float speed)
        {
            if (_phase != Phase.Up || _player.IsSeated || speed < Mathf.Min(fallSpeed, impactDamageStart)) return;
            Vector3 launch = _player.Motor.BaseVelocity;
            if (IsServer)
            {
                // Server-owned (the host's own player, an NPC). This arrives in the middle of the controller's own update: switching it
                // off there isn't safe, so on the next physics step.
                _pendingLanding = true;
                _pendingLaunch = launch;
                _pendingLandingSpeed = speed;
            }
            else
            {
                RequestLandingRpc(launch, speed);
            }
        }

        /// <summary>SERVER: the owner landed hard.</summary>
        [Rpc(SendTo.Server)]
        private void RequestLandingRpc(Vector3 launch, float speed, RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
            if (!(launch.sqrMagnitude < 10000f) || !(speed >= 0f && speed < 100f)) return;   // over 100 m/s, or NaN: not a real landing
            ServerLanded(launch, speed);
        }

        /// <summary>SERVER: a landing at this speed: knocked down if hard enough (feet first, no push), then the damage.</summary>
        private void ServerLanded(Vector3 launch, float speed)
        {
            if (_phase != Phase.Up || _player.IsSeated) return;
            if (speed >= fallSpeed) ServerKnockDown(launch, transform.position, Vector3.zero);
            ServerLandingDamage(speed);   // CharacterRagdoll.Impacts.cs; after the knockdown, so going down keeps the launch
        }
    }
}
