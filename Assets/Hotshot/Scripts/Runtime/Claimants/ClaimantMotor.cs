using System;
using UnityEngine;
using Hotshot.Cargo;
using Hotshot.Characters;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>What's physically true of it. What it wants is ClaimantGoal.</summary>
    public enum ClaimantSituation { Ground, Air, Holding, Dead }

    /// <summary>
    /// Gets the claimant to its goal, from whatever situation it's in: on the ground, in the air or holding on to the
    /// vehicle. Its body is a real physics body (a sphere on the Ragdoll layer: it hits the world and vehicles, not
    /// people), simulated on the server and moved only by forces:
    ///
    ///   Ground:  it drives itself toward its place, up to its running speed, held at standing height above the ground.
    ///            Crouched long enough beside the vehicle, it leaps: one push toward where the vehicle will be.
    ///   Air:     it falls. Leaping at the vehicle, its Hold hands grab whatever part of it they touch (ClaimantHolds).
    ///            Tumbling, it can't grab until it has got itself together.
    ///   Holding: only its hands hold it, pulling it toward where it wants to be. Wanting to be anywhere else, it jumps off.
    ///   Dead:    it lets go of everything and lies where it falls.
    /// A vehicle hitting it hard on the ground sends it tumbling.
    ///
    /// This object is always the middle of its body. ClaimantBody poses the rest, turned to Facing.
    /// FixedUpdate is the physics; Update is what every machine works out for itself (where it is on the vehicle,
    /// which way it faces, how the ride feels). The others play the server's body back (ClaimantMotor.Net.cs).
    /// </summary>
    [DefaultExecutionOrder(50)]   // after the vehicle has moved this frame
    [DisallowMultipleComponent]
    public sealed partial class ClaimantMotor : NetBehaviour
    {
        /// <summary>m from the ground to the middle of its body, standing on its hands.</summary>
        public const float BodyHeight = 1.1f;

        private const float TeleportDistance = 5f;   // the vehicle moved further than this in a frame: placed, not driven
        private const float GrabDistance = 1.5f;     // m from someone on foot it stops to grab them
        private const float CatchUp = 1.6f;          // per second: how eagerly it closes the last few metres to its place
        private const float GatherTime = 0.3f;
        private const float LeapTime = 0.6f;         // s from leaving the ground to reaching the vehicle
        private const float TumbleTime = 1.6f;
        private const float LeapRange = 3.2f;        // m, flat, from where it would land
        private const float LandingHeight = 1.7f;    // m: it aims for the vehicle's nearest point to here
        private const float Clearance = 0.55f;       // m its body keeps from the vehicle's surface...
        private const float Reach = 0.9f;            // ...and the furthest it hangs from it
        private const float ArriveDistance = 0.8f;   // m from its place on the vehicle: there
        private const float StandFrequency = 3f;     // Hz: how firmly it holds itself at standing height...
        private const float StandDamping = 0.8f;     // ...and how little it bounces
        private const float GroundProbe = 0.6f;      // m below standing height the ground still counts as under it
        private const float FallDelay = 0.2f;        // s with no ground under it before it's falling
        private const string PhysicsLayer = "Ragdoll";

        [Tooltip("What kind of claimant it is.")]
        [SerializeField] private ClaimantProfile profile;
        [Tooltip("What it wants. It goes after whatever vehicle this is on.")]
        [SerializeField] private CargoLoad cargo;
        [Tooltip("Where it runs to with the cargo, or when it flees: an empty object somewhere on the map. It runs straight there, and stays.")]
        [SerializeField] private Transform den;

        private Vector3 _vehiclePosition;
        private Vector3 _vehicleVelocity;
        private Matrix4x4 _vehicleBefore;           // the vehicle, last frame
        private Vector3 _rideVelocity, _jolt;       // how fast the vehicle moves where the body is, and how that just changed
        private Vector3 _leapTo;                    // in the vehicle's space
        private Vector3 _outward = Vector3.right;   // away from the surface it's on, in the vehicle's space
        private Vector3 _along = Vector3.forward;   // the way its body lies along that surface, level, in the vehicle's space
        private Vector3 _load;
        private float _crouched;                    // s
        private ClaimantBody _body;
        private ClaimantGrips _grips;

        private Rigidbody _rb;
        private Rigidbody _vehicleBody;
        private ClaimantHolds _holds;
        private Quaternion _facing = Quaternion.identity;
        private bool _grounded;
        private float _floor;                       // the ground's height under it, while grounded
        private float _ungrounded;                  // s

        /// <summary>What kind of claimant it is. Everything about it that can be tuned is in here.</summary>
        public ClaimantProfile Profile
        {
            get
            {
                if (profile != null) return profile;
                Debug.LogError($"[ClaimantMotor] {name}: no Profile, so it's using the defaults. Make one with " +
                               "Create > Hotshot > Claimant Profile.", this);
                return profile = ScriptableObject.CreateInstance<ClaimantProfile>();
            }
        }

        /// <summary>SERVER: a hand was torn off its hold (the arm, 0-based).</summary>
        public event Action<int> HandTorn;

        public ClaimantSituation Situation { get; private set; }
        /// <summary>Seconds in this situation.</summary>
        public float SituationTime { get; private set; }
        public bool OnGround => Situation == ClaimantSituation.Ground;
        public bool IsHolding => Situation == ClaimantSituation.Holding;

        /// <summary>Where it wants to be. The server decides (ClaimantMind).</summary>
        public ClaimantGoal Goal { get; private set; } = ClaimantGoal.Beside(new Vector3(3.1f, 0f, -1.4f));
        /// <summary>Gathering itself to leap.</summary>
        public bool IsCrouching => OnGround && Goal.Kind == GoalKind.Aboard;
        /// <summary>How it got into the air, while it's there.</summary>
        public ClaimantFlight Flight { get; private set; }
        public float LeapProgress => Mathf.Clamp01(SituationTime / LeapTime);
        /// <summary>How fast its body is moving (world). On the others, played back from the server.</summary>
        public Vector3 Velocity { get; private set; }
        /// <summary>Which way its body faces (ClaimantBody turns to this).</summary>
        public Quaternion Facing => _facing;
        /// <summary>How its body is swinging about on the vehicle (world): its speed relative to the vehicle, scaled down.</summary>
        public Vector3 Sway => Vector3.ClampMagnitude((Velocity - _rideVelocity) * 0.08f, 0.5f);
        /// <summary>How hard the vehicle is throwing it about (m/s²), smoothed. Bumps cancel out; swerves and braking don't.</summary>
        public float Load => _load.magnitude;
        /// <summary>What each arm is for. The server decides (ClaimantMind).</summary>
        public ClaimantJobs Jobs { get; private set; }
        /// <summary>The hands holding it on.</summary>
        public ClaimantHolds Holds => _holds;

        public CargoLoad Cargo => cargo;
        /// <summary>The person it's after instead of the cargo, or null. The server decides (ClaimantMind).</summary>
        public CharacterRoot Prey { get; private set; }
        public LayerMask GroundLayers => Profile.running.ground;
        /// <summary>It has taken the cargo.</summary>
        public bool HasCargo => cargo != null && cargo.State == CargoState.Held;
        public bool IsCarrying => HasCargo && Jobs.Count(JobKind.Carry, _body.ArmCount) > 0;

        /// <summary>The vehicle its cargo is on.</summary>
        public Transform Vehicle => cargo != null ? cargo.Vehicle : null;
        public ClaimantGrips Grips => _grips ??= new ClaimantGrips(Vehicle);

        /// <summary>The fastest it can run right now. The server decides (ClaimantMind).</summary>
        public float Speed { get; private set; }
        /// <summary>How fast the vehicle is going (world).</summary>
        public Vector3 VehicleVelocity => _vehicleVelocity;
        /// <summary>Where it is, in the vehicle's space.</summary>
        public Vector3 Here { get; private set; }
        /// <summary>It has climbed to where it wants to be, near enough.</summary>
        public bool HasArrived => IsHolding && Vector3.Distance(Goal.Place, Here) < ArriveDistance;
        /// <summary>Away from the surface it's on: out from a side, up from the roof (world).</summary>
        public Vector3 Outward => Vehicle.TransformDirection(_outward);
        /// <summary>How its body lies on the vehicle, in the vehicle's space.</summary>
        public Quaternion Lie => Quaternion.LookRotation(_along, Vector3.up);

        /// <summary>It has somewhere to run to.</summary>
        public bool HasDen => den != null;

        // ============================================================
        // SETUP
        // ============================================================

        private void Awake()
        {
            _body = GetComponent<ClaimantBody>();
            _holds = new ClaimantHolds(this, _body);
            BuildPhysics();
        }

        /// <summary>
        /// Its physics body: a Rigidbody here and a sphere on a child on the Ragdoll layer (it hits the world and
        /// vehicles, not people or bullets). Kinematic until the server takes it over in Begin.
        /// </summary>
        private void BuildPhysics()
        {
            ClaimantProfile.Physical tuning = Profile.physical;
            if (!TryGetComponent(out _rb)) _rb = gameObject.AddComponent<Rigidbody>();
            _rb.isKinematic = true;
            _rb.mass = tuning.mass;
            _rb.constraints = RigidbodyConstraints.FreezeRotation;   // it turns for looks (Facing); physics doesn't
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

            var shape = new GameObject("Physics");
            shape.transform.SetParent(transform, false);
            int layer = LayerMask.NameToLayer(PhysicsLayer);
            if (layer >= 0) shape.layer = layer;
            else Debug.LogError($"[ClaimantMotor] {name}: no '{PhysicsLayer}' layer, so its body will hit people too.", this);
            shape.AddComponent<SphereCollider>().radius = tuning.radius;
        }

        /// <summary>Spawned: appear beside the vehicle, in this situation.</summary>
        private void Begin(ClaimantSituation situation)
        {
            if (cargo == null)
            {
                Debug.LogError($"[ClaimantMotor] {name}: no Cargo, so there's nothing for it to go after.", this);
                return;
            }
            if (Vehicle == null)
            {
                Debug.LogError($"[ClaimantMotor] {name}: the Cargo's Spot isn't on a vehicle (no Rigidbody above it).", this);
                return;
            }
            _vehicleBody = Vehicle.GetComponent<Rigidbody>();
            if (_vehicleBody == null)
                Debug.LogError($"[ClaimantMotor] {name}: the vehicle '{Vehicle.name}' has no Rigidbody, so it can't hold on.", this);
            if (den == null)
                Debug.LogError($"[ClaimantMotor] {name}: no Den, so it has nowhere to take the cargo or flee to.", this);

            // The server simulates the body; the others play it back (ClaimantMotor.Net.cs).
            _rb.isKinematic = !IsServer;
            _rb.interpolation = IsServer ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;
            _rb.collisionDetectionMode = IsServer ? CollisionDetectionMode.ContinuousDynamic
                                                  : CollisionDetectionMode.ContinuousSpeculative;
            transform.rotation = Quaternion.identity;
            _rb.rotation = Quaternion.identity;

            _vehiclePosition = Vehicle.position;
            _vehicleBefore = Vehicle.localToWorldMatrix;
            Velocity = Vector3.zero;
            AppearBeside();
            Enter(situation);
            Here = Vehicle.InverseTransformPoint(transform.position);
        }

        private void AppearBeside()
        {
            Vector3 position = Ground(PlaceBeside) + Vector3.up * BodyHeight;
            transform.position = position;
            _rb.position = position;
            if (!_rb.isKinematic) _rb.linearVelocity = Vector3.zero;
            _facing = Quaternion.LookRotation(Flat(Vehicle.position - position).normalized + Vector3.forward * 1e-4f, Vector3.up);
        }

        // ============================================================
        // EVERY FRAME, EVERY MACHINE
        // ============================================================

        private void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (!IsSpawned || Vehicle == null || dt <= 0f) return;   // reported in Begin

            Vector3 moved = Vehicle.position - _vehiclePosition;
            _vehiclePosition = Vehicle.position;
            if (moved.magnitude > TeleportDistance)
            {
                moved = Vector3.zero;
                if (IsServer && OnGround && IsWithVehicle) AppearBeside();
            }
            _vehicleVelocity = moved / Time.deltaTime;

            if (IsServer) Velocity = _rb.linearVelocity;
            else Follow(dt);   // the server's body, played back
            Here = Vehicle.InverseTransformPoint(transform.position);
            FeelRide(dt);

            SituationTime += dt;
            _crouched = IsCrouching ? _crouched + dt : 0f;
            if (IsHolding) LieAgainst(Here, 1f - Mathf.Exp(-8f * dt));
            Face(dt);
            NetTick();
        }

        /// <summary>Running: the way it runs, or standing, at what it's after. On or leaping at the vehicle: lying along it.</summary>
        private void Face(float dt)
        {
            Quaternion wanted = _facing;
            switch (Situation)
            {
                case ClaimantSituation.Ground:
                    Vector3 facing = Flat(Velocity).magnitude > 1f ? Flat(Velocity) : Flat(LookAt - transform.position);
                    if (facing.sqrMagnitude > 0.01f) wanted = Quaternion.LookRotation(facing, Vector3.up);
                    break;
                case ClaimantSituation.Holding:
                case ClaimantSituation.Air when Flight.Aimed:
                    wanted = Vehicle.rotation * Lie;
                    break;
            }
            _facing = Quaternion.Slerp(_facing, wanted, 1f - Mathf.Exp(-8f * dt));
        }

        /// <summary>Start a situation. Everything it needs is set up here, whatever came before (every machine).</summary>
        private void Enter(ClaimantSituation situation)
        {
            ClaimantSituation before = Situation;
            Situation = situation;
            SituationTime = 0f;
            _ungrounded = 0f;

            switch (situation)
            {
                case ClaimantSituation.Air when Flight.Aimed:
                    _leapTo = OnVehicle(Goal.Place);
                    _along = Flat(Vehicle.InverseTransformDirection(_facing * Vector3.forward));
                    LieAgainst(_leapTo, 1f);
                    return;   // the arms keep the jobs they have

                case ClaimantSituation.Holding:
                    LieAgainst(Here, 1f);
                    break;

                case ClaimantSituation.Dead:
                    if (IsServer && before == ClaimantSituation.Holding) Fling(ThrownPush);
                    if (IsServer && before == ClaimantSituation.Ground)
                        _rb.linearVelocity = Flat(_rb.linearVelocity) * 0.8f + Vector3.up * 2f;
                    _holds.ReleaseAll();
                    break;
            }
            Jobs = Jobs.AllHolding(_body.ArmCount, HasCargo && situation != ClaimantSituation.Dead);
        }

        /// <summary>SERVER: where it wants to be. Say it as often as you like: only changes are sent.</summary>
        public void ServerGo(ClaimantGoal goal)
        {
            if (!RequireServer()) return;
            Goal = goal;
        }

        /// <summary>SERVER: nothing is holding it any more (ClaimantMind decides). Still half on, it's thrown clear.</summary>
        public void ServerLoseHold()
        {
            if (!RequireServer() || !IsHolding) return;
            Goal = ClaimantGoal.Beside(Flat(Here));   // it'll have to think again
            if (_holds.Count > 0) Fling(ThrownPush);
            Launch(new ClaimantFlight { Push = ThrownPush, Tumbling = true });
        }

        /// <summary>SERVER: dead. It goes limp where it is, and stays.</summary>
        public void ServerDie()
        {
            if (!RequireServer()) return;
            if (Situation != ClaimantSituation.Dead) Decide(ClaimantSituation.Dead);
        }

        // ============================================================
        // PHYSICS (server; the hands on every machine)
        // ============================================================

        private void FixedUpdate()
        {
            if (!IsSpawned || Vehicle == null) return;
            float dt = Time.fixedDeltaTime;
            bool server = IsServer;
            Vector3 body = server ? _rb.position : transform.position;

            bool handsOn = Situation == ClaimantSituation.Holding ||
                           (Situation == ClaimantSituation.Air && Goal.Kind == GoalKind.Aboard && !Flight.Tumbling);
            _holds.Step(dt, body, server ? _rb : null, _vehicleBody, handsOn, Vehicle.TransformPoint(Goal.Place),
                        server ? HandTorn : null);
            if (!server) return;

            _grounded = FindGround(body, out _floor);
            _ungrounded = _grounded ? 0f : _ungrounded + dt;

            switch (Situation)
            {
                case ClaimantSituation.Ground:
                    Run(dt);
                    if (_crouched >= GatherTime && CanLeap) LeapAboard();
                    else if (_ungrounded > FallDelay) Launch(new ClaimantFlight());   // off an edge, or knocked flying
                    break;

                case ClaimantSituation.Air:
                    if (_holds.Count > 0) Decide(ClaimantSituation.Holding);
                    else if (_grounded && _rb.linearVelocity.y <= 0.5f && SituationTime > 0.15f &&
                             (!Flight.Tumbling || SituationTime >= TumbleTime))
                        Decide(ClaimantSituation.Ground);
                    break;

                case ClaimantSituation.Holding:
                    if (Goal.Kind != GoalKind.Aboard) JumpOff();
                    break;
            }
        }

        /// <summary>SERVER: hit hard by a vehicle on the ground or in the air, it tumbles wherever that sends it.</summary>
        private void OnCollisionEnter(Collision collision)
        {
            if (!IsSpawned || !IsServer || collision.rigidbody == null) return;
            if (Situation is ClaimantSituation.Holding or ClaimantSituation.Dead || Flight.Tumbling) return;
            if (collision.relativeVelocity.magnitude < Profile.physical.knockSpeed) return;
            _holds.ReleaseAll();
            Launch(new ClaimantFlight { Tumbling = true });
        }

        // ============================================================
        // ON THE GROUND
        // ============================================================

        private Vector3 PlaceBeside => Vehicle.position + Quaternion.Euler(0f, Vehicle.eulerAngles.y, 0f) * Flat(Goal.Place);
        /// <summary>Its goal is somewhere by the vehicle, so it moves with it.</summary>
        private bool IsWithVehicle => Goal.Kind is GoalKind.Beside or GoalKind.Aboard;

        /// <summary>What it's after on the ground: someone, its den or the vehicle.</summary>
        private Vector3 LookAt =>
            Goal.Kind == GoalKind.Prey && Prey != null ? Prey.transform.position
            : Goal.Kind == GoalKind.Den && den != null ? den.position
            : Vehicle.position;

        /// <summary>
        /// SERVER: toward its place at up to its running speed, held at standing height. It would like to keep pace
        /// with the vehicle as well, but it can't run faster than it can run.
        /// </summary>
        private void Run(float dt)
        {
            Vector3 place = PlaceBeside, paceOf = Flat(_vehicleVelocity);
            if (Goal.Kind == GoalKind.Prey && Prey != null)
            {
                Vector3 prey = Prey.transform.position;
                place = prey + Flat(transform.position - prey).normalized * GrabDistance;
                paceOf = Vector3.zero;
            }
            else if (Goal.Kind == GoalKind.Den && den != null)
            {
                place = den.position;
                paceOf = Vector3.zero;
            }

            // Close the gap no faster than it could stop again when it gets there.
            Vector3 gap = Flat(place - _rb.position);
            float closing = Mathf.Min(gap.magnitude * CatchUp, Mathf.Sqrt(Profile.running.acceleration * gap.magnitude));
            Vector3 wanted = Vector3.ClampMagnitude(paceOf + gap.normalized * closing, Speed);

            Vector3 flat = Flat(_rb.linearVelocity);
            Vector3 accel = (Vector3.MoveTowards(flat, wanted, Profile.running.acceleration * dt) - flat) / dt;

            // Held up at standing height by its arms: a spring on the ground's height, cancelling gravity.
            if (_grounded)
            {
                float omega = 2f * Mathf.PI * StandFrequency;
                float error = _floor + BodyHeight - _rb.position.y;
                accel.y = Mathf.Clamp(error * omega * omega - _rb.linearVelocity.y * 2f * StandDamping * omega
                                      - Physics.gravity.y, 0f, 60f);
            }
            _rb.AddForce(accel, ForceMode.Acceleration);
        }

        /// <summary>The ground under the body, within reach of standing on it.</summary>
        private bool FindGround(Vector3 body, out float floor)
        {
            floor = 0f;
            Vector3 from = body + Vector3.up * 0.5f;
            if (!Physics.Raycast(from, Vector3.down, out RaycastHit hit, 0.5f + BodyHeight + GroundProbe, GroundLayers,
                                 QueryTriggerInteraction.Ignore))
                return false;
            floor = hit.point.y;
            return true;
        }

        /// <summary>SERVER: how fast it can run.</summary>
        public void ServerSetSpeed(float speed)
        {
            if (!RequireServer()) return;
            Speed = speed;
        }

        /// <summary>
        /// How the vehicle moves where the creature is: the jolt that swings it, and the load on its hands. It
        /// follows one spot on the vehicle from last frame to this one, so its own movement doesn't count.
        /// </summary>
        private void FeelRide(float dt)
        {
            Matrix4x4 now = Vehicle.localToWorldMatrix;
            Vector3 velocity = (now.MultiplyPoint3x4(Here) - _vehicleBefore.MultiplyPoint3x4(Here)) / Time.deltaTime;
            _vehicleBefore = now;

            _jolt = velocity - _rideVelocity;
            _rideVelocity = velocity;
            if (_jolt.magnitude > 30f) _jolt = Vector3.zero;   // the vehicle was teleported

            // Smoothed as a vector, so bumps cancel out and only real swerves and braking count.
            _load = Vector3.Lerp(_load, Flat(_jolt) / dt, 1f - Mathf.Exp(-12f * dt));
        }

        /// <summary>The nearest spot to a point where its body fits on the outside of the vehicle (the vehicle's space).</summary>
        public Vector3 OnVehicle(Vector3 point) => Grips.KeepNear(point, Clearance, Reach);

        /// <summary>Near enough to the vehicle to leap onto it from where it is.</summary>
        public bool CanLeap => OnGround && Flat(Landing - Here).magnitude < LeapRange;

        /// <summary>The nearest part of the vehicle to where it is now (the vehicle's space).</summary>
        public Vector3 Landing => Grips.KeepNear(new Vector3(Here.x, LandingHeight, Here.z), Clearance, Clearance + 0.05f);

        // ============================================================
        // INTO THE AIR (server)
        // ============================================================

        /// <summary>One push, so it reaches where its landing spot will be by then. Its hands do the rest.</summary>
        private void LeapAboard()
        {
            Vector3 target = Vehicle.TransformPoint(OnVehicle(Goal.Place));
            Vector3 targetVelocity = _vehicleBody != null ? _vehicleBody.GetPointVelocity(target) : _vehicleVelocity;
            Vector3 there = target + targetVelocity * LeapTime;
            _rb.linearVelocity = (there - _rb.position) / LeapTime - Physics.gravity * (0.5f * LeapTime);
            Launch(new ClaimantFlight { Aimed = true });
        }

        /// <summary>Let go and push off, clear of the side it's on, under control.</summary>
        private void JumpOff()
        {
            Fling(JumpOffPush);
            Launch(new ClaimantFlight { Push = JumpOffPush });
        }

        /// <summary>Let go of everything, moving like the vehicle where it is plus this push.</summary>
        private void Fling(Vector3 push)
        {
            _holds.ReleaseAll();
            Vector3 ride = _vehicleBody != null ? _vehicleBody.GetPointVelocity(_rb.position) : _vehicleVelocity;
            _rb.linearVelocity = ride + push;
        }

        /// <summary>Clear of the side it's on, under control.</summary>
        private Vector3 JumpOffPush =>
            Flat(_vehicleVelocity) * -0.05f + Vehicle.right * (Mathf.Sign(Here.x) * 5f) + Vector3.up * 4.5f;

        /// <summary>Away from the middle of the vehicle, however it comes.</summary>
        private Vector3 ThrownPush =>
            Flat(_vehicleVelocity) * -0.14f + Vehicle.TransformDirection(Flat(Here).normalized * 4f) + Vector3.up * 3.2f;

        // ============================================================
        // ON THE VEHICLE
        // ============================================================

        /// <summary>Work out which way the surface here faces, and lie level along it. Blend 1 = at once.</summary>
        private void LieAgainst(Vector3 at, float blend)
        {
            Vector3 away = (at - Grips.Nearest(at)).normalized;
            if (away != Vector3.zero) _outward = Vector3.Lerp(_outward, away, blend).normalized;

            Vector3 level = Vector3.Cross(_outward, Vector3.up);
            Vector3 along = level.magnitude > 0.3f
                ? level * Mathf.Sign(Vector3.Dot(level, _along))   // on a side: whichever way it's facing already
                : Vector3.ProjectOnPlane(_along, _outward);        // on top: any way is level
            if (along.sqrMagnitude > 1e-4f) _along = along.normalized;
        }

        /// <summary>SERVER: give an arm a job.</summary>
        public void ServerSetJob(int arm, ArmJob job)
        {
            if (!RequireServer()) return;
            ClaimantJobs jobs = Jobs;
            jobs[arm] = job;
            Jobs = jobs;
        }

        // ============================================================
        // HELPERS
        // ============================================================

        /// <summary>The ground above or below a point. With none there, the point at this object's height.</summary>
        public Vector3 Ground(Vector3 point)
        {
            Vector3 from = new(point.x, transform.position.y + 3f, point.z);
            return Physics.Raycast(from, Vector3.down, out RaycastHit hit, 12f, GroundLayers, QueryTriggerInteraction.Ignore)
                ? hit.point
                : new Vector3(point.x, transform.position.y, point.z);
        }

        private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
    }
}
