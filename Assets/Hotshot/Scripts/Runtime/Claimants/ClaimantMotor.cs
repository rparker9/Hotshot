using UnityEngine;
using Hotshot.Cargo;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    public enum ClaimantState { Running, Gathering, Leaping, Clinging, Thrown }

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
        private const float GatherTime = 0.3f;
        private const float ThrownTime = 1.6f;
        private const float LeapRange = 4f;          // m from its place beside the vehicle
        private const float BodyHeight = 1.1f;
        private const float MaxInward = 0.3f;        // m the swing may carry it into the vehicle

        [Tooltip("The vehicle it runs beside and leaps onto.")]
        [SerializeField] private Transform follow;
        [Tooltip("What it wants.")]
        [SerializeField] private CargoLoad cargo;

        [Header("Running")]
        [Tooltip("Its place beside the vehicle (x right, z forward).")]
        [Unit("m")][SerializeField] private Vector3 offset = new(3.1f, 0f, -1.4f);
        [Tooltip("How hard it corrects when out of place (per second).")]
        [SerializeField, Min(0f)] private float catchUp = 1.6f;
        [Tooltip("The most speed it adds to catch up.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float maxCatchUp = 12f;
        [Tooltip("What it runs on. Leave vehicles out.")]
        [SerializeField] private LayerMask groundLayers = 1;

        [Header("Leaping and clinging")]
        [Tooltip("Where its body hangs, in the vehicle's space.")]
        [Unit("m")][SerializeField] private Vector3 clingAt = new(1.75f, 1.75f, -1.2f);
        [Tooltip("Where its body hangs when it's desperate: over the cargo.")]
        [Unit("m")][SerializeField] private Vector3 overCargo = new(1.15f, 2.25f, -1.3f);
        [Unit("s")][SerializeField, Min(0.1f)] private float leapTime = 0.6f;
        [Unit("m")][SerializeField, Min(0f)] private float leapHeight = 0.95f;
        [Tooltip("How firmly its arms hold its body in place. Lower = swings further.")]
        [SerializeField, Min(1f)] private float swingStiffness = 45f;
        [SerializeField, Min(0f)] private float swingDamping = 5f;

        [Header("Shaking it off")]
        [Tooltip("It holds on without effort below this.")]
        [Unit("m/s²")][SerializeField, Min(0f)] private float comfortableLoad = 7f;
        [Tooltip("Strain per second for each m/s² above that. Full strain (1) throws it off.")]
        [SerializeField, Min(0f)] private float strainRate = 0.04f;
        [Tooltip("Strain it recovers per second when the ride is calm.")]
        [SerializeField, Min(0f)] private float recovery = 0.15f;

        private Vector3 _followPosition;
        private Vector3 _vehicleVelocity;
        private Vector3 _leapFrom;                  // in the vehicle's space
        private Vector3 _anchor, _anchorVelocity;   // where it hangs from, and how fast that moves
        private Vector3 _swayVelocity;
        private Vector3 _hang;                      // where the body hangs now, in the vehicle's space
        private Vector3 _load;
        private ClaimantBody _body;

        public ClaimantState State { get; private set; }
        /// <summary>Seconds in this state.</summary>
        public float StateTime { get; private set; }
        public float LeapProgress => Mathf.Clamp01(StateTime / leapTime);
        public Vector3 Velocity { get; private set; }
        /// <summary>How far the body has swung from where it hangs (world).</summary>
        public Vector3 Sway { get; private set; }
        /// <summary>0 = firm grip, 1 = thrown off.</summary>
        public float Strain { get; private set; }

        public ClaimantMood Mood { get; private set; }
        public CargoLoad Cargo => cargo;
        public bool IsCarrying => Mood == ClaimantMood.Carrying && cargo != null && cargo.State == CargoState.Held;

        public Transform Vehicle => follow;
        public Vector3 ClingAt => clingAt;
        /// <summary>Away from the vehicle, on the side it clings to.</summary>
        public Vector3 Outward => follow.right * Mathf.Sign(clingAt.x);

        private bool OnGround => State is ClaimantState.Running or ClaimantState.Gathering;

        // ============================================================
        // STATES
        // ============================================================

        private void Awake() => _body = GetComponent<ClaimantBody>();

        /// <summary>Spawned: appear beside the vehicle, in this state.</summary>
        private void Begin(ClaimantState state)
        {
            if (follow == null)
            {
                Debug.LogError($"[ClaimantMotor] {name}: nothing to Follow, so it won't move.", this);
                return;
            }
            if (cargo == null)
                Debug.LogError($"[ClaimantMotor] {name}: no Cargo, so there's nothing for it to steal.", this);

            _followPosition = follow.position;
            Velocity = Vector3.zero;
            AppearBeside();
            Enter(state);
        }

        private void AppearBeside()
        {
            transform.position = PlaceBeside;
            transform.position = Ground(transform.position);
        }

        /// <summary>Start a state. Everything it needs is set up here, whatever came before.</summary>
        private void Enter(ClaimantState state)
        {
            bool wasOnGround = OnGround;
            State = state;
            StateTime = 0f;

            switch (state)
            {
                case ClaimantState.Running:
                    Strain = 0f;
                    transform.position = Ground(transform.position);
                    transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
                    Velocity = Flat(Velocity);
                    break;

                case ClaimantState.Leaping:
                    // From the ground beneath it to the middle of its body.
                    if (wasOnGround) transform.position += Vector3.up * BodyHeight;
                    _leapFrom = follow.InverseTransformPoint(transform.position);
                    break;

                case ClaimantState.Clinging:
                    Strain = 0f;
                    Sway = Vector3.zero;
                    _hang = clingAt;
                    _swayVelocity = Outward * -3.4f + Vector3.down * 1.6f;   // it hits hard
                    _anchor = follow.TransformPoint(clingAt);
                    _anchorVelocity = _vehicleVelocity;
                    _load = Vector3.zero;
                    break;

                case ClaimantState.Thrown:
                    Velocity = Flat(_vehicleVelocity) * 0.86f + Outward * 4f + Vector3.up * 3.2f;
                    break;
            }
        }

        private void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (!IsSpawned || follow == null || dt <= 0f) return;   // reported in Begin

            Vector3 moved = follow.position - _followPosition;
            _followPosition = follow.position;
            if (moved.magnitude > TeleportDistance)
            {
                moved = Vector3.zero;
                if (OnGround) AppearBeside();
            }
            _vehicleVelocity = moved / Time.deltaTime;

            StateTime += dt;
            switch (State)
            {
                case ClaimantState.Running: Run(dt); break;
                case ClaimantState.Gathering:
                    Run(dt);
                    if (StateTime >= GatherTime) Decide(ClaimantState.Leaping);
                    break;
                case ClaimantState.Leaping: Leap(dt); break;
                case ClaimantState.Clinging: Cling(dt); break;
                case ClaimantState.Thrown: Tumble(dt); break;
            }

            NetTick(dt);
        }

        // ============================================================
        // ON THE GROUND
        // ============================================================

        private Vector3 PlaceBeside => follow.position + Quaternion.Euler(0f, follow.eulerAngles.y, 0f) * offset;

        private void Run(float dt)
        {
            Vector3 correction = Vector3.ClampMagnitude(Flat(PlaceBeside - transform.position) * catchUp, maxCatchUp);
            Vector3 wanted = Flat(_vehicleVelocity) + correction;
            Velocity = Vector3.Lerp(Velocity, wanted, 1f - Mathf.Exp(-8f * dt));
            transform.position = Ground(transform.position + Velocity * dt);

            if (Velocity.magnitude > 1f) TurnToward(Quaternion.LookRotation(Velocity, Vector3.up), dt);
        }

        /// <summary>SERVER: gather and leap onto the vehicle. False if it isn't running beside it.</summary>
        public bool ServerTryLeap()
        {
            if (!RequireServer()) return false;
            if (follow == null || State != ClaimantState.Running) return false;
            if (Flat(PlaceBeside - transform.position).magnitude > LeapRange) return false;
            Decide(ClaimantState.Gathering);
            return true;
        }

        // ============================================================
        // LEAPING
        // ============================================================

        /// <summary>An arc worked out in the vehicle's space, so it lands however the vehicle moves meanwhile.</summary>
        private void Leap(float dt)
        {
            float t = LeapProgress;
            Vector3 position = follow.TransformPoint(Vector3.Lerp(_leapFrom, clingAt, t))
                             + Vector3.up * (Mathf.Sin(Mathf.PI * t) * leapHeight);
            Velocity = (position - transform.position) / dt;
            transform.position = position;
            TurnToward(follow.rotation, dt);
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
            Vector3 anchor = follow.TransformPoint(clingAt);
            Vector3 anchorVelocity = (anchor - _anchor) / Time.deltaTime;
            Vector3 change = anchorVelocity - _anchorVelocity;
            if (change.magnitude > 30f) change = Vector3.zero;   // the vehicle was teleported
            _anchor = anchor;
            _anchorVelocity = anchorVelocity;

            _swayVelocity += (-Sway * swingStiffness - _swayVelocity * swingDamping) * dt;
            _swayVelocity -= change;
            Sway = Vector3.ClampMagnitude(Sway + _swayVelocity * dt, 1.1f);

            // Bounce off the side of the vehicle instead of swinging through it.
            float inward = -Vector3.Dot(Sway, Outward);
            if (inward > MaxInward)
            {
                Sway += Outward * (inward - MaxInward);
                float into = Vector3.Dot(_swayVelocity, Outward);
                if (into < 0f) _swayVelocity -= Outward * (into * 1.25f);
            }

            // Climb to wherever its mood wants it.
            bool desperate = Mood == ClaimantMood.Desperate;
            _hang = Vector3.MoveTowards(_hang, desperate ? overCargo : clingAt, (desperate ? 4.5f : 2.6f) * dt);

            transform.position = follow.TransformPoint(_hang) + Sway;
            TurnToward(follow.rotation, dt);
            Velocity = anchorVelocity + _swayVelocity;

            // Smoothed as a vector, so bumps cancel out and only real swerves and braking count.
            _load = Vector3.Lerp(_load, Flat(change) / dt, 1f - Mathf.Exp(-12f * dt));
            float over = _load.magnitude - comfortableLoad;
            Strain = Mathf.Clamp01(Strain + (over > 0f ? over * strainRate * Mood.Burden(_body.ArmCount) : -recovery) * dt);
            if (Strain >= 1f) Decide(ClaimantState.Thrown);
        }

        // ============================================================
        // THROWN OFF
        // ============================================================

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
            if (StateTime >= ThrownTime) Decide(ClaimantState.Running);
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