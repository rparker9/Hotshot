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
    /// vehicle. Update is the whole of it: what each situation does, and what ends it.
    ///
    /// On the ground this object is the point beneath the creature; off the ground it's the middle of its body.
    /// ClaimantBody poses the rest.
    ///
    /// Written as if there were one machine: every machine runs this, and Decide (ClaimantMotor.Net.cs) makes
    /// only the server's changes of situation count.
    /// </summary>
    [DefaultExecutionOrder(50)]   // after the vehicle has moved this frame
    [DisallowMultipleComponent]
    public sealed partial class ClaimantMotor : NetBehaviour
    {
        private const float TeleportDistance = 5f;   // moved further than this in a frame: placed, not driven
        private const float GrabDistance = 1.5f;     // m from someone on foot it stops to grab them
        private const float CatchUp = 1.6f;          // per second: how eagerly it closes the last few metres to its place
        private const float GatherTime = 0.3f;
        private const float LeapTime = 0.6f;
        private const float LeapHeight = 0.95f;      // m
        private const float SwingDamping = 5f;
        private const float Gravity = 14f;
        private const float TumbleTime = 1.6f;
        private const float LeapRange = 3.2f;        // m, flat, from where it would land
        private const float LandingHeight = 1.7f;    // m: it aims for the vehicle's nearest point to here
        private const float BodyHeight = 1.1f;       // m above the ground, on its hands...
        private const float LyingHeight = 0.4f;      // ...and rolling on it
        private const float MaxInward = 0.3f;        // m the swing may carry it into the vehicle
        private const float Clearance = 0.55f;       // m its body keeps from the vehicle's surface...
        private const float Reach = 0.9f;            // ...and the furthest it hangs from it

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
        private Vector3 _leapFrom, _leapTo;         // in the vehicle's space
        private Vector3 _swayVelocity;
        private Vector3 _hang;                      // where the body hangs now, in the vehicle's space
        private Vector3 _outward = Vector3.right;   // away from the surface it's on, in the vehicle's space
        private Vector3 _along = Vector3.forward;   // the way its body lies along that surface, level, in the vehicle's space
        private Vector3 _load;
        private float _crouched;                    // s
        private ClaimantBody _body;
        private ClaimantGrips _grips;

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
        /// <summary>Where this leap lands, in the vehicle's space.</summary>
        public Vector3 LeapTo => _leapTo;
        /// <summary>The way it's climbing, in the vehicle's space (0.6 m at most).</summary>
        public Vector3 Heading => IsHolding ? Vector3.ClampMagnitude(Goal.Place - _hang, 0.6f) : Vector3.zero;
        /// <summary>It has climbed to where it wants to be, near enough.</summary>
        public bool HasArrived => IsHolding && Vector3.Distance(Goal.Place, _hang) < 0.5f;
        /// <summary>Away from the surface it's on: out from a side, up from the roof (world).</summary>
        public Vector3 Outward => Vehicle.TransformDirection(_outward);
        /// <summary>How its body lies on the vehicle, in the vehicle's space.</summary>
        public Quaternion Lie => Quaternion.LookRotation(_along, Vector3.up);

        /// <summary>It has somewhere to run to.</summary>
        public bool HasDen => den != null;

        // ============================================================
        // SITUATIONS
        // ============================================================

        private void Awake() => _body = GetComponent<ClaimantBody>();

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

            if (den == null)
                Debug.LogError($"[ClaimantMotor] {name}: no Den, so it has nowhere to take the cargo or flee to.", this);

            _vehiclePosition = Vehicle.position;
            _vehicleBefore = Vehicle.localToWorldMatrix;
            Velocity = Vector3.zero;
            AppearBeside();
            Enter(situation);
            Here = Vehicle.InverseTransformPoint(transform.position);
        }

        private void AppearBeside()
        {
            transform.position = PlaceBeside;
            transform.position = Ground(transform.position);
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
                if (OnGround && IsWithVehicle) AppearBeside();
            }
            _vehicleVelocity = moved / Time.deltaTime;
            FeelRide(dt);

            SituationTime += dt;
            _crouched = IsCrouching ? _crouched + dt : 0f;
            switch (Situation)
            {
                case ClaimantSituation.Ground:
                    Run(dt);
                    if (_crouched >= GatherTime && CanLeap) Launch(new ClaimantFlight { Aimed = true });
                    break;

                case ClaimantSituation.Air:
                    if (Flight.Aimed) Leap(dt);
                    else Fall(dt);
                    break;

                case ClaimantSituation.Holding:
                    Cling(dt);
                    if (Goal.Kind != GoalKind.Aboard) Launch(new ClaimantFlight { Push = JumpOffPush });
                    break;

                case ClaimantSituation.Dead:
                    Roll(dt);
                    break;
            }
            NetTick();
            Here = Vehicle.InverseTransformPoint(transform.position);
        }

        /// <summary>Start a situation. Everything it needs is set up here, whatever came before.</summary>
        private void Enter(ClaimantSituation situation)
        {
            ClaimantSituation before = Situation;
            Situation = situation;
            SituationTime = 0f;

            // On the ground this object is beneath the body, and off it it's the middle of it.
            if (before == ClaimantSituation.Ground && situation != ClaimantSituation.Ground)
                transform.position += Vector3.up * BodyHeight;

            switch (situation)
            {
                case ClaimantSituation.Ground:
                    transform.position = Ground(transform.position);
                    transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
                    Velocity = Flat(Velocity);
                    break;

                case ClaimantSituation.Air when Flight.Aimed:
                    _leapFrom = Vehicle.InverseTransformPoint(transform.position);
                    _leapTo = OnVehicle(Goal.Place);
                    _along = Flat(Vehicle.InverseTransformDirection(transform.forward));
                    LieAgainst(_leapTo, 1f);
                    return;   // the arms keep the jobs they have

                case ClaimantSituation.Air:
                    Velocity = Flat(_vehicleVelocity) + Flight.Push;
                    break;

                case ClaimantSituation.Holding:
                    Sway = Vector3.zero;
                    _hang = before == ClaimantSituation.Air ? _leapTo : OnVehicle(Goal.Place);   // joined late: already there
                    LieAgainst(_hang, 1f);
                    _swayVelocity = Outward * -3.4f + Vector3.down * 1.6f;   // it hits hard
                    break;

                case ClaimantSituation.Dead:
                    if (before == ClaimantSituation.Holding) Velocity = Flat(_vehicleVelocity) + ThrownPush;
                    if (before == ClaimantSituation.Ground) Velocity = Flat(Velocity) * 0.8f + Vector3.up * 2f;
                    break;   // in the air already: it carries on falling
            }
            Jobs = Jobs.AllHolding(_body.ArmCount, HasCargo && situation != ClaimantSituation.Dead);
        }

        /// <summary>SERVER: where it wants to be. Say it as often as you like: only changes are sent.</summary>
        public void ServerGo(ClaimantGoal goal)
        {
            if (!RequireServer()) return;
            Goal = goal;
        }

        /// <summary>SERVER: nothing is holding it any more.</summary>
        public void ServerLoseHold()
        {
            if (!RequireServer() || !IsHolding) return;
            Goal = ClaimantGoal.Beside(Flat(Here));   // it'll have to think again
            Launch(new ClaimantFlight { Push = ThrownPush, Tumbling = true });
        }

        /// <summary>SERVER: dead. It goes limp where it is, and stays.</summary>
        public void ServerDie()
        {
            if (!RequireServer()) return;
            if (Situation != ClaimantSituation.Dead) Decide(ClaimantSituation.Dead);
        }

        // ============================================================
        // ON THE GROUND
        // ============================================================

        private Vector3 PlaceBeside => Vehicle.position + Quaternion.Euler(0f, Vehicle.eulerAngles.y, 0f) * Flat(Goal.Place);
        /// <summary>Its goal is somewhere by the vehicle, so it moves with it.</summary>
        private bool IsWithVehicle => Goal.Kind is GoalKind.Beside or GoalKind.Aboard;

        private void Run(float dt)
        {
            Vector3 place = PlaceBeside, paceOf = Flat(_vehicleVelocity), lookAt = Vehicle.position;
            if (Goal.Kind == GoalKind.Prey && Prey != null)
            {
                // At someone on foot: up to them, whatever the vehicle is doing.
                lookAt = Prey.transform.position;
                place = lookAt + Flat(transform.position - lookAt).normalized * GrabDistance;
                paceOf = Vector3.zero;
            }
            else if (Goal.Kind == GoalKind.Den && den != null)
            {
                place = lookAt = den.position;
                paceOf = Vector3.zero;
            }

            // Close the gap no faster than it could stop again when it gets there.
            Vector3 gap = Flat(place - transform.position);
            float closing = Mathf.Min(gap.magnitude * CatchUp, Mathf.Sqrt(Profile.running.acceleration * gap.magnitude));

            // It would like to keep pace with the vehicle as well, but it can't run faster than it can run.
            Vector3 wanted = Vector3.ClampMagnitude(paceOf + gap.normalized * closing, Speed);
            Velocity = Vector3.MoveTowards(Velocity, wanted, Profile.running.acceleration * dt);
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

        /// <summary>The nearest spot to a point where its body fits on the outside of the vehicle (the vehicle's space).</summary>
        public Vector3 OnVehicle(Vector3 point) => Grips.KeepNear(point, Clearance, Reach);

        /// <summary>Near enough to the vehicle to leap onto it from where it is.</summary>
        public bool CanLeap => OnGround && Flat(Landing - Here).magnitude < LeapRange;

        /// <summary>The nearest part of the vehicle to where it is now (the vehicle's space).</summary>
        public Vector3 Landing => Grips.KeepNear(new Vector3(Here.x, LandingHeight, Here.z), Clearance, Clearance + 0.05f);

        // ============================================================
        // IN THE AIR
        // ============================================================

        /// <summary>An arc worked out in the vehicle's space, so it lands however the vehicle moves meanwhile.</summary>
        private void Leap(float dt)
        {
            float t = LeapProgress;
            Vector3 position = Vehicle.TransformPoint(Vector3.Lerp(_leapFrom, _leapTo, t))
                             + Vector3.up * (Mathf.Sin(Mathf.PI * t) * LeapHeight);
            Velocity = (position - transform.position) / dt;
            transform.position = position;
            TurnToward(Vehicle.rotation * Lie, dt);
            if (t >= 1f) Decide(ClaimantSituation.Holding);
        }

        /// <summary>Clear of the side it's on, under control.</summary>
        private Vector3 JumpOffPush =>
            Flat(_vehicleVelocity) * -0.05f + Vehicle.right * (Mathf.Sign(Here.x) * 5f) + Vector3.up * 4.5f;

        /// <summary>Away from the middle of the vehicle, however it comes.</summary>
        private Vector3 ThrownPush =>
            Flat(_vehicleVelocity) * -0.14f + Vehicle.TransformDirection(Flat(Here).normalized * 4f) + Vector3.up * 3.2f;

        /// <summary>Under control it lands on its hands. Tumbling, it rolls until it has got itself together.</summary>
        private void Fall(float dt)
        {
            if (Flight.Tumbling)
            {
                Roll(dt);
                if (SituationTime >= TumbleTime) Decide(ClaimantSituation.Ground);
                return;
            }
            if (Drop(BodyHeight, dt)) Decide(ClaimantSituation.Ground);
        }

        /// <summary>Through the air, bouncing, sliding and coming to rest.</summary>
        private void Roll(float dt)
        {
            float falling = Mathf.Max(0f, -Velocity.y);
            if (Drop(LyingHeight, dt)) Velocity = Flat(Velocity) * Mathf.Exp(-2.6f * dt) + Vector3.up * (falling * 0.38f);
        }

        /// <summary>Falls for one frame, stopping this far above the ground. True if it's on it.</summary>
        private bool Drop(float height, float dt)
        {
            Velocity += Vector3.down * (Gravity * dt);
            Vector3 position = transform.position + Velocity * dt;
            float floor = Ground(position).y + height;
            bool down = position.y <= floor && Velocity.y <= 0f;
            if (down) position.y = floor;
            transform.position = position;
            return down;
        }

        // ============================================================
        // HOLDING ON
        // ============================================================

        /// <summary>
        /// A weight on a spring. When the vehicle changes velocity the body doesn't, so relative to the
        /// vehicle it's thrown the other way. That one line is the whole swing.
        /// </summary>
        private void Cling(float dt)
        {
            _swayVelocity += (-Sway * Profile.grip.swingStiffness - _swayVelocity * SwingDamping) * dt;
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
        /// Toward its goal, round the outside of the vehicle. Only hands that have hold of something can move
        /// it, so it slows each time one lets go to reach ahead, and with one hand on it can't move at all.
        /// </summary>
        private void Climb(float dt)
        {
            float pull = Mathf.Clamp01((_body.HandsFixed - 1f) / (_body.ArmCount - 1));
            float step = Profile.grip.climbSpeed * pull * dt;
            Vector3 next = Grips.KeepNear(Vector3.MoveTowards(_hang, Goal.Place, step), Clearance, Reach);

            // Straight into something, like the cab between it and the far door: go up and over.
            bool blocked = Vector3.Distance(next, _hang) < step * 0.3f && Vector3.Distance(Goal.Place, _hang) > step;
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
        // HELPERS
        // ============================================================

        private void TurnToward(Quaternion rotation, float dt) =>
            transform.rotation = Quaternion.Slerp(transform.rotation, rotation, 1f - Mathf.Exp(-8f * dt));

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