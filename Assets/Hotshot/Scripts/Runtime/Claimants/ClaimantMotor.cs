using UnityEngine;
using Hotshot.Cargo;
using Hotshot.Characters;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    public enum ClaimantState { Running, Gathering, Leaping, Clinging, Thrown, Charging, JumpingOff, Escaping, Dead }

    /// <summary>
    /// Moves the claimant: beside a vehicle, onto it, with it, and off it again. On the ground this object is
    /// the point beneath the creature; off the ground it's the middle of its body. ClaimantBody poses the rest.
    ///
    /// Written as if there were one machine: every machine runs this, and Decide (ClaimantMotor.Net.cs) makes
    /// only the server's changes of state count.
    /// </summary>
    [DefaultExecutionOrder(50)]   // after the vehicle has moved this frame
    [DisallowMultipleComponent]
    public sealed partial class ClaimantMotor : NetBehaviour
    {
        private const float TeleportDistance = 5f;   // moved further than this in a frame: placed, not driven
        private const float GrabDistance = 1.5f;     // m from someone on foot it stops to grab them
        private const float GatherTime = 0.3f;
        private const float ThrownTime = 1.6f;
        private const float LeapRange = 3.2f;        // m, flat, from where it would land
        private const float LandingHeight = 1.7f;    // m: it aims for the vehicle's nearest point to here
        private const float BodyHeight = 1.1f;
        private const float MaxInward = 0.3f;        // m the swing may carry it into the vehicle
        private const float Clearance = 0.55f;       // m its body keeps from the vehicle's surface...
        private const float Reach = 0.9f;            // ...and the furthest it hangs from it

        [Tooltip("What it wants. It goes after whatever vehicle this is on.")]
        [SerializeField] private CargoLoad cargo;
        [Tooltip("Where it runs to with the cargo, or when it flees: an empty object somewhere on the map. It runs straight there, and stays.")]
        [SerializeField] private Transform den;

        [Header("Running")]
        [Tooltip("How eagerly it closes the last few metres to its place (per second).")]
        [SerializeField, Min(0.1f)] private float catchUp = 1.6f;
        [Tooltip("How quickly it can speed up, slow down and turn. Lower = overshoots more when the vehicle brakes or swerves.")]
        [Unit("m/s²")][SerializeField, Min(1f)] private float acceleration = 12f;
        [Tooltip("What it runs on. Leave vehicles out.")]
        [SerializeField] private LayerMask groundLayers = 1;

        [Header("Leaping and clinging")]
        [Unit("s")][SerializeField, Min(0.1f)] private float leapTime = 0.6f;
        [Unit("m")][SerializeField, Min(0f)] private float leapHeight = 0.95f;
        [Tooltip("How firmly its arms hold its body in place. Lower = swings further.")]
        [SerializeField, Min(1f)] private float swingStiffness = 45f;
        [SerializeField, Min(0f)] private float swingDamping = 5f;
        [Tooltip("How fast it climbs about with all its hands on. With fewer, it's slower.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float climbSpeed = 1.4f;

        private Vector3 _vehiclePosition;
        private Vector3 _vehicleVelocity;
        private Matrix4x4 _vehicleBefore;           // the vehicle, last frame
        private Vector3 _rideVelocity, _jolt;       // how fast the vehicle moves where the body is, and how that just changed
        private Vector3 _leapFrom, _leapTo;         // in the vehicle's space
        private Vector3 _swayVelocity;
        private Vector3 _hang;                      // where the body hangs now, in the vehicle's space
        private Vector3 _outward = Vector3.right;   // away from the surface it's on, in the vehicle's space
        private Vector3 _along = Vector3.forward;   // the way its body lies along that surface, level, in the vehicle's space
        private Vector3 _load;
        private ClaimantBody _body;
        private ClaimantGrips _grips;

        public ClaimantState State { get; private set; }
        /// <summary>Seconds in this state.</summary>
        public float StateTime { get; private set; }
        public float LeapProgress => Mathf.Clamp01(StateTime / leapTime);
        public Vector3 Velocity { get; private set; }
        /// <summary>How far the body has swung from where it hangs (world).</summary>
        public Vector3 Sway { get; private set; }
        /// <summary>How hard the vehicle is throwing it about (m/s²), smoothed. Bumps cancel out; swerves and braking don't.</summary>
        public float Load => _load.magnitude;
        /// <summary>What each arm is for. The server decides (ClaimantMind).</summary>
        public ClaimantJobs Jobs { get; private set; }

        public CargoLoad Cargo => cargo;
        /// <summary>The person it's after instead of the cargo, or null. The server decides (ClaimantMind).</summary>
        public CharacterRoot Prey { get; private set; }
        public LayerMask GroundLayers => groundLayers;
        /// <summary>It has taken the cargo.</summary>
        public bool HasCargo => cargo != null && cargo.State == CargoState.Held;
        public bool IsCarrying => HasCargo && Jobs.Count(JobKind.Carry, _body.ArmCount) > 0;

        /// <summary>The vehicle its cargo is on.</summary>
        public Transform Vehicle => cargo != null ? cargo.Vehicle : null;
        public ClaimantGrips Grips => _grips ??= new ClaimantGrips(Vehicle);

        /// <summary>
        /// Where it wants its body, in the vehicle's space. The server decides (ClaimantMind); on the ground it
        /// runs there, and on the vehicle it climbs there.
        /// </summary>
        public Vector3 Place { get; private set; } = StartPlace;
        private static readonly Vector3 StartPlace = new(3.1f, 0f, -1.4f);

        /// <summary>The fastest it can run right now. The server decides (ClaimantMind).</summary>
        public float Speed { get; private set; }
        /// <summary>How fast the vehicle is going (world).</summary>
        public Vector3 VehicleVelocity => _vehicleVelocity;
        /// <summary>Where it is, in the vehicle's space.</summary>
        public Vector3 Here { get; private set; }
        /// <summary>Where this leap lands, in the vehicle's space.</summary>
        public Vector3 LeapTo => _leapTo;
        /// <summary>The way it's climbing, in the vehicle's space (0.6 m at most).</summary>
        public Vector3 Heading => State == ClaimantState.Clinging ? Vector3.ClampMagnitude(Place - _hang, 0.6f) : Vector3.zero;
        /// <summary>It has climbed to where it wants to be, near enough.</summary>
        public bool HasArrived => State == ClaimantState.Clinging && Vector3.Distance(Place, _hang) < 0.5f;
        /// <summary>Away from the surface it's on: out from a side, up from the roof (world).</summary>
        public Vector3 Outward => Vehicle.TransformDirection(_outward);
        /// <summary>How its body lies on the vehicle, in the vehicle's space.</summary>
        public Quaternion Lie => Quaternion.LookRotation(_along, Vector3.up);

        public bool OnGround => WithVehicle || State is ClaimantState.Charging or ClaimantState.Escaping;
        /// <summary>On the ground, keeping to a place beside the vehicle.</summary>
        private bool WithVehicle => State is ClaimantState.Running or ClaimantState.Gathering;

        /// <summary>It has somewhere to run to.</summary>
        public bool HasDen => den != null;

        // ============================================================
        // STATES
        // ============================================================

        private void Awake() => _body = GetComponent<ClaimantBody>();

        /// <summary>Spawned: appear beside the vehicle, in this state.</summary>
        private void Begin(ClaimantState state)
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

            if (den == null)
                Debug.LogError($"[ClaimantMotor] {name}: no Den, so it has nowhere to take the cargo or flee to.", this);

            _vehiclePosition = Vehicle.position;
            _vehicleBefore = Vehicle.localToWorldMatrix;
            Velocity = Vector3.zero;
            AppearBeside();
            Enter(state);
            Here = Vehicle.InverseTransformPoint(transform.position);
        }

        private void AppearBeside()
        {
            transform.position = PlaceBeside;
            transform.position = Ground(transform.position);
        }

        /// <summary>Start a state. Everything it needs is set up here, whatever came before.</summary>
        private void Enter(ClaimantState state)
        {
            bool wasOnGround = OnGround, wasLeaping = State == ClaimantState.Leaping, wasClinging = State == ClaimantState.Clinging;
            State = state;
            StateTime = 0f;

            switch (state)
            {
                case ClaimantState.Running:
                case ClaimantState.Escaping:
                    transform.position = Ground(transform.position);
                    transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
                    Velocity = Flat(Velocity);
                    Jobs = Jobs.AllHolding(_body.ArmCount, HasCargo);
                    break;

                case ClaimantState.Leaping:
                    // From the ground beneath it to the middle of its body.
                    if (wasOnGround) transform.position += Vector3.up * BodyHeight;
                    _leapFrom = Vehicle.InverseTransformPoint(transform.position);
                    _leapTo = Grips.KeepNear(Place, Clearance, Reach);
                    _along = Flat(Vehicle.InverseTransformDirection(transform.forward));
                    LieAgainst(_leapTo, 1f);
                    break;

                case ClaimantState.Clinging:
                    Jobs = Jobs.AllHolding(_body.ArmCount, HasCargo);
                    Sway = Vector3.zero;
                    _hang = wasLeaping ? _leapTo : Grips.KeepNear(Place, Clearance, Reach);   // joined late: already there
                    LieAgainst(_hang, 1f);
                    _swayVelocity = Outward * -3.4f + Vector3.down * 1.6f;   // it hits hard
                    break;

                case ClaimantState.JumpingOff:
                    Jobs = Jobs.AllHolding(_body.ArmCount, HasCargo);
                    Velocity = Flat(_vehicleVelocity) * 0.95f
                             + Vehicle.right * (Mathf.Sign(Here.x) * 5f)   // clear of the side it's on
                             + Vector3.up * 4.5f;
                    break;

                case ClaimantState.Dead when wasOnGround:
                    Jobs = Jobs.AllHolding(_body.ArmCount, false);
                    transform.position += Vector3.up * BodyHeight;
                    Velocity = Flat(Velocity) * 0.8f + Vector3.up * 2f;
                    break;

                case ClaimantState.Dead when !wasClinging:
                    Jobs = Jobs.AllHolding(_body.ArmCount, false);
                    break;   // in the air: carry on falling

                case ClaimantState.Dead:     // on the vehicle: it drops off it
                case ClaimantState.Thrown:
                    Jobs = Jobs.AllHolding(_body.ArmCount, HasCargo);
                    Velocity = Flat(_vehicleVelocity) * 0.86f
                             + Vehicle.TransformDirection(Flat(Here).normalized * 4f)   // away from its middle
                             + Vector3.up * 3.2f;
                    break;
            }
        }

        private void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (!IsSpawned || Vehicle == null || dt <= 0f) return;   // reported in Begin

            Vector3 moved = Vehicle.position - _vehiclePosition;
            _vehiclePosition = Vehicle.position;
            if (moved.magnitude > TeleportDistance)
            {
                moved = Vector3.zero;
                if (WithVehicle) AppearBeside();
            }
            _vehicleVelocity = moved / Time.deltaTime;
            FeelRide(dt);

            StateTime += dt;
            switch (State)
            {
                case ClaimantState.Running:
                case ClaimantState.Charging:
                case ClaimantState.Escaping: Run(dt); break;
                case ClaimantState.Gathering:
                    Run(dt);
                    if (StateTime >= GatherTime) Decide(ClaimantState.Leaping);
                    break;
                case ClaimantState.Leaping: Leap(dt); break;
                case ClaimantState.Clinging: Cling(dt); break;
                case ClaimantState.Thrown:
                    Tumble(dt);
                    if (StateTime >= ThrownTime) Decide(ClaimantState.Running);
                    break;
                case ClaimantState.Dead: Tumble(dt); break;   // and stay there
                case ClaimantState.JumpingOff: JumpOff(dt); break;
            }
            NetTick();
            Here = Vehicle.InverseTransformPoint(transform.position);
        }

        // ============================================================
        // ON THE GROUND
        // ============================================================

        private Vector3 PlaceBeside => Vehicle.position + Quaternion.Euler(0f, Vehicle.eulerAngles.y, 0f) * Flat(Place);

        private void Run(float dt)
        {
            Vector3 place = PlaceBeside, paceOf = Flat(_vehicleVelocity), lookAt = Vehicle.position;
            if (State == ClaimantState.Charging && Prey != null)
            {
                // At someone on foot: up to them, whatever the vehicle is doing.
                lookAt = Prey.transform.position;
                place = lookAt + Flat(transform.position - lookAt).normalized * GrabDistance;
                paceOf = Vector3.zero;
            }
            else if (State == ClaimantState.Escaping)
            {
                place = lookAt = den.position;
                paceOf = Vector3.zero;
            }

            // Close the gap no faster than it could stop again when it gets there.
            Vector3 gap = Flat(place - transform.position);
            float closing = Mathf.Min(gap.magnitude * catchUp, Mathf.Sqrt(acceleration * gap.magnitude));

            // It would like to keep pace with the vehicle as well, but it can't run faster than it can run.
            Vector3 wanted = Vector3.ClampMagnitude(paceOf + gap.normalized * closing, Speed);
            Velocity = Vector3.MoveTowards(Velocity, wanted, acceleration * dt);
            transform.position = Ground(transform.position + Velocity * dt);

            // The way it's running or, standing still, at what it's after.
            Vector3 facing = Velocity.magnitude > 1f ? Velocity : Flat(lookAt - transform.position);
            if (facing.sqrMagnitude > 0.01f) TurnToward(Quaternion.LookRotation(facing, Vector3.up), dt);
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

        /// <summary>SERVER: how fast it can run.</summary>
        public void ServerSetSpeed(float speed)
        {
            if (!RequireServer()) return;
            Speed = speed;
        }

        /// <summary>SERVER: where it wants its body, in the vehicle's space.</summary>
        public void ServerSetPlace(Vector3 place)
        {
            if (!RequireServer()) return;
            Place = place;
        }

        /// <summary>SERVER: run straight at its prey, who is on foot.</summary>
        public void ServerCharge()
        {
            if (!RequireServer()) return;
            if (State == ClaimantState.Running && Prey != null) Decide(ClaimantState.Charging);
        }

        /// <summary>SERVER: back to running with the vehicle.</summary>
        public void ServerStopCharging()
        {
            if (!RequireServer()) return;
            if (State == ClaimantState.Charging) Decide(ClaimantState.Running);
        }

        /// <summary>The nearest spot to a point where its body fits on the outside of the vehicle (the vehicle's space).</summary>
        public Vector3 OnVehicle(Vector3 point) => Grips.KeepNear(point, Clearance, Reach);

        /// <summary>Near enough to the vehicle to leap onto it from where it is.</summary>
        public bool CanLeap => State == ClaimantState.Running && Flat(Landing - Here).magnitude < LeapRange;

        /// <summary>The nearest part of the vehicle to where it is now.</summary>
        private Vector3 Landing => Grips.KeepNear(new Vector3(Here.x, LandingHeight, Here.z), Clearance, Clearance + 0.05f);

        /// <summary>SERVER: gather and leap onto the nearest part of the vehicle.</summary>
        public void ServerLeap()
        {
            if (!RequireServer() || !CanLeap) return;
            Place = Landing;
            Decide(ClaimantState.Gathering);
        }

        // ============================================================
        // LEAPING
        // ============================================================

        /// <summary>An arc worked out in the vehicle's space, so it lands however the vehicle moves meanwhile.</summary>
        private void Leap(float dt)
        {
            float t = LeapProgress;
            Vector3 position = Vehicle.TransformPoint(Vector3.Lerp(_leapFrom, _leapTo, t))
                             + Vector3.up * (Mathf.Sin(Mathf.PI * t) * leapHeight);
            Velocity = (position - transform.position) / dt;
            transform.position = position;
            TurnToward(Vehicle.rotation * Lie, dt);
            if (t >= 1f) Decide(ClaimantState.Clinging);
        }

        // ============================================================
        // CLINGING
        // ============================================================

        /// <summary>
        /// A weight on a spring. When the vehicle changes velocity the body doesn't, so relative to the
        /// vehicle it's thrown the other way. That one line is the whole swing.
        /// </summary>
        private void Cling(float dt)
        {
            _swayVelocity += (-Sway * swingStiffness - _swayVelocity * swingDamping) * dt;
            _swayVelocity -= _jolt;
            Sway = Vector3.ClampMagnitude(Sway + _swayVelocity * dt, 1.1f);

            // Bounce off the side of the vehicle instead of swinging through it.
            float inward = -Vector3.Dot(Sway, Outward);
            if (inward > MaxInward)
            {
                Sway += Outward * (inward - MaxInward);
                float into = Vector3.Dot(_swayVelocity, Outward);
                if (into < 0f) _swayVelocity -= Outward * (into * 1.25f);
            }

            Climb(dt);
            transform.position = Vehicle.TransformPoint(_hang) + Sway;
            TurnToward(Vehicle.rotation * Lie, dt);
            Velocity = _rideVelocity + _swayVelocity;
        }

        /// <summary>
        /// Toward its place, round the outside of the vehicle. Only hands that have hold of something can move
        /// it, so it slows each time one lets go to reach ahead, and with one hand on it can't move at all.
        /// </summary>
        private void Climb(float dt)
        {
            float pull = Mathf.Clamp01((_body.HandsFixed - 1f) / (_body.ArmCount - 1));
            float step = climbSpeed * pull * dt;
            Vector3 next = Grips.KeepNear(Vector3.MoveTowards(_hang, Place, step), Clearance, Reach);

            // Straight into something, like the cab between it and the far door: go up and over.
            bool blocked = Vector3.Distance(next, _hang) < step * 0.3f && Vector3.Distance(Place, _hang) > step;
            if (blocked) next = Grips.KeepNear(_hang + Vector3.up * step, Clearance, Reach);

            _hang = next;
            LieAgainst(_hang, 1f - Mathf.Exp(-8f * dt));
        }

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
        // AWAY TO ITS DEN
        // ============================================================

        /// <summary>SERVER: jump off the vehicle, to run to its den.</summary>
        public void ServerJumpOff()
        {
            if (!RequireServer()) return;
            if (State == ClaimantState.Clinging && HasDen) Decide(ClaimantState.JumpingOff);
        }

        /// <summary>SERVER: on the ground already: run to its den.</summary>
        public void ServerEscape()
        {
            if (!RequireServer()) return;
            if (State == ClaimantState.Running && HasDen) Decide(ClaimantState.Escaping);
        }

        private void JumpOff(float dt)
        {
            Velocity += Vector3.down * (14f * dt);
            Vector3 position = transform.position + Velocity * dt;
            float floor = Ground(position).y + BodyHeight;
            bool landed = position.y <= floor && Velocity.y < 0f;
            if (landed) position.y = floor;
            transform.position = position;
            if (landed) Decide(ClaimantState.Escaping);
        }

        // ============================================================
        // THROWN OFF
        // ============================================================

        /// <summary>SERVER: nothing is holding it any more.</summary>
        public void ServerFall()
        {
            if (!RequireServer()) return;
            if (State == ClaimantState.Clinging) Decide(ClaimantState.Thrown);
        }

        /// <summary>SERVER: dead. It goes limp where it is, and stays.</summary>
        public void ServerDie()
        {
            if (!RequireServer()) return;
            if (State != ClaimantState.Dead) Decide(ClaimantState.Dead);
        }

        /// <summary>Through the air, bouncing, sliding and coming to rest.</summary>
        private void Tumble(float dt)
        {
            Velocity += Vector3.down * (14f * dt);
            Vector3 position = transform.position + Velocity * dt;

            float floor = Ground(position).y + 0.4f;
            if (position.y < floor)
            {
                position.y = floor;
                float bounce = Mathf.Max(0f, -Velocity.y) * 0.38f;
                Velocity = Flat(Velocity) * Mathf.Exp(-2.6f * dt) + Vector3.up * bounce;
            }
            transform.position = position;
        }

        // ============================================================
        // HELPERS
        // ============================================================

        private void TurnToward(Quaternion rotation, float dt) =>
            transform.rotation = Quaternion.Slerp(transform.rotation, rotation, 1f - Mathf.Exp(-8f * dt));

        /// <summary>The ground above or below a point. With none there, the point at this object's height.</summary>
        public Vector3 Ground(Vector3 point)
        {
            Vector3 from = new(point.x, transform.position.y + 3f, point.z);
            return Physics.Raycast(from, Vector3.down, out RaycastHit hit, 12f, groundLayers, QueryTriggerInteraction.Ignore)
                ? hit.point
                : new Vector3(point.x, transform.position.y, point.z);
        }

        private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
    }
}