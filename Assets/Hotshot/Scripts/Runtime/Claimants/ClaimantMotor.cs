using System;
using UnityEngine;
using Hotshot.Cargo;
using Hotshot.Characters;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>What's physically true of it, read off its body. What it wants is ClaimantGoal.</summary>
    public enum ClaimantSituation { Ground, Air, Holding, Dead }

    /// <summary>
    /// The claimant's front door: what the mind (ClaimantMind and its urges) tells the body, and what the body tells the
    /// mind. The body is ClaimantMass, beside this; nothing here moves anything.
    ///
    ///   Mind to body: where it wants to be (ServerGo: a ClaimantGoal), what each tentacle is for (ServerSetJob), who it's
    ///   after (ServerSetPrey), how fast it can go (ServerSetSpeed), letting go (ServerLoseHold), dying (ServerDie).
    ///   Body to mind: its situation (holding the vehicle, on the ground, in the air, dead), where it is on the vehicle
    ///   (Here), how hard the ride is throwing it about (Load), whether it's there (HasArrived), whether a tentacle is
    ///   touching what its job needs (ClaimantMass.IsTouching), a tentacle torn off (HandTorn), losing its hold (LostHold).
    ///   Work tentacles: where a Pull, Carry or Grab tentacle has to reach (WorkTarget), on every machine.
    ///
    /// Written as if there were one machine: the server decides, ClaimantMotor.Net.cs syncs the decisions.
    /// </summary>
    [DefaultExecutionOrder(50)]   // after the vehicle and the body have moved this frame
    [DisallowMultipleComponent]
    [RequireComponent(typeof(ClaimantMass))]
    public sealed partial class ClaimantMotor : NetBehaviour
    {
        private const float TeleportDistance = 5f;   // the vehicle moved further than this in a frame: placed, not driven
        private const float ChestHeight = 1.1f;      // m up a person
        private const float SeatedChestHeight = 0.9f;
        private const float PullReach = 0.12f;       // m a strap gives each time it's yanked
        private const float CarryHeight = 0.55f;     // m the cargo rides above the knot

        [Tooltip("What kind of claimant it is.")]
        [SerializeField] private ClaimantProfile profile;
        // What it's after, and where it goes home to: given by whoever spawns it (ServerSetUp).
        private CargoLoad cargo;
        private Transform den;

        private ClaimantMass _mass;
        private Rigidbody _vehicleBody;
        private Bounds _bounds;
        private Vector3 _vehiclePosition, _vehicleVelocity, _rideVelocity, _jolt, _load;
        private Matrix4x4 _vehicleBefore;
        private float _holdingSince;
        private bool _ready;

        /// <summary>What kind of claimant it is. Everything about its mind that can be tuned is in here.</summary>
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

        /// <summary>SERVER: a tentacle was torn off its hold.</summary>
        public event Action<int> HandTorn;
        /// <summary>SERVER: it was holding the vehicle and now nothing is: how long it had held on (s).</summary>
        public event Action<float> LostHold;

        public ClaimantSituation Situation { get; private set; }
        /// <summary>Seconds in this situation.</summary>
        public float SituationTime { get; private set; }
        public bool OnGround => Situation == ClaimantSituation.Ground;
        public bool IsHolding => Situation == ClaimantSituation.Holding;

        /// <summary>Where it wants to be. The server decides (ClaimantMind).</summary>
        public ClaimantGoal Goal { get; private set; } = ClaimantGoal.Beside(new Vector3(3.1f, 0f, -1.4f));
        /// <summary>What each tentacle is for. The server decides (ClaimantMind).</summary>
        public ClaimantJobs Jobs { get; private set; }
        /// <summary>The person it's after instead of the cargo, or null. The server decides (ClaimantMind).</summary>
        public CharacterRoot Prey { get; private set; }
        /// <summary>The fastest it can go right now. The server decides (ClaimantMind).</summary>
        public float Speed { get; private set; }

        public CargoLoad Cargo => cargo;
        public LayerMask GroundLayers => Profile.running.ground;
        /// <summary>It has taken the cargo.</summary>
        public bool HasCargo => cargo != null && cargo.State == CargoState.Held;
        public bool IsCarrying => HasCargo && Jobs.Count(JobKind.Carry, _mass.ArmCount) > 0;
        /// <summary>It has somewhere to run to.</summary>
        public bool HasDen => den != null;

        /// <summary>The vehicle its cargo is on.</summary>
        public Transform Vehicle => cargo != null ? cargo.Vehicle : null;
        /// <summary>The box around the whole vehicle, in its space.</summary>
        public Bounds Bounds => _bounds;
        /// <summary>How fast the vehicle is going (world).</summary>
        public Vector3 VehicleVelocity => _vehicleVelocity;
        /// <summary>Where its knot is, in the vehicle's space.</summary>
        public Vector3 Here { get; private set; }
        /// <summary>How hard the vehicle is throwing it about (m/s²), smoothed. Bumps cancel out; swerves and braking don't.</summary>
        public float Load => _load.magnitude;
        /// <summary>It's where it wants to be, near enough.</summary>
        public bool HasArrived => _mass.Arrived;

        // ============================================================
        // SETUP
        // ============================================================

        /// <summary>
        /// SERVER, before it spawns: the cargo it's after (it goes after whatever vehicle that's on) and its den (where it
        /// takes the cargo, or flees to; null: it runs off and stays away).
        /// </summary>
        public void ServerSetUp(CargoLoad cargoLoad, Transform home)
        {
            if (IsSpawned)
            {
                Debug.LogError($"[ClaimantMotor] {name}: ServerSetUp has to come before it spawns.", this);
                return;
            }
            cargo = cargoLoad;
            den = home;
        }

        private void Awake()
        {
            _mass = GetComponent<ClaimantMass>();
            _mass.Torn += arm => HandTorn?.Invoke(arm);
        }

        /// <summary>Spawned: everything it needs from the scene.</summary>
        private void Begin()
        {
            if (cargo == null)
            {
                Debug.LogError($"[ClaimantMotor] {name}: no Cargo (ServerSetUp before spawning it), so there's nothing for it to go after.", this);
                return;
            }
            if (Vehicle == null || !Vehicle.TryGetComponent(out _vehicleBody))
            {
                Debug.LogError($"[ClaimantMotor] {name}: the Cargo's Spot isn't on a vehicle with a Rigidbody.", this);
                return;
            }
            if (IsServer && den == null)   // only the server goes anywhere
                Debug.LogError($"[ClaimantMotor] {name}: no Den, so it has nowhere to take the cargo or flee to.", this);

            _bounds = MeasureBounds(Vehicle);
            _vehiclePosition = Vehicle.position;
            _vehicleBefore = Vehicle.localToWorldMatrix;
            Here = Vehicle.InverseTransformPoint(transform.position);
            _ready = true;
        }

        private static Bounds MeasureBounds(Transform vehicle)
        {
            bool any = false;
            Bounds bounds = default;
            foreach (Collider c in vehicle.GetComponentsInChildren<Collider>())
            {
                if (c.isTrigger || !c.enabled) continue;
                Bounds world = c.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = world.center + Vector3.Scale(world.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 local = vehicle.InverseTransformPoint(corner);
                    if (!any) { bounds = new Bounds(local, Vector3.zero); any = true; }
                    else bounds.Encapsulate(local);
                }
            }
            if (!any) Debug.LogError($"[ClaimantMotor] '{vehicle.name}' has no colliders.", vehicle);
            return bounds;
        }

        // ============================================================
        // EVERY FRAME
        // ============================================================

        private void Update()
        {
            if (!IsSpawned || !_ready) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (dt <= 0f) return;

            Vector3 moved = Vehicle.position - _vehiclePosition;
            _vehiclePosition = Vehicle.position;
            if (moved.magnitude > TeleportDistance) moved = Vector3.zero;
            _vehicleVelocity = moved / Time.deltaTime;
            Here = Vehicle.InverseTransformPoint(transform.position);
            FeelRide(dt);
            SituationTime += dt;

            if (IsServer)
            {
                ReadSituation();
                TellBody();
            }
            NetTick();
        }

        /// <summary>Whoever carries the cargo places it: on every machine, above the knot.</summary>
        private void LateUpdate()
        {
            if (_ready && IsSpawned && IsCarrying)
                cargo.PlaceAt(_mass.transform.position + Vector3.up * (_mass.Radius + CarryHeight), Quaternion.identity);
        }

        /// <summary>SERVER: what its body is doing, from the physics.</summary>
        private void ReadSituation()
        {
            if (Situation == ClaimantSituation.Dead) return;
            ClaimantSituation now = _mass.HoldsOn(_vehicleBody) > 0 ? ClaimantSituation.Holding
                                  : _mass.Grounded ? ClaimantSituation.Ground
                                  : ClaimantSituation.Air;
            if (now == Situation) return;

            if (Situation == ClaimantSituation.Holding)
            {
                // Off the vehicle. Wanting to be on it, that wasn't by choice.
                float heldFor = Time.time - _holdingSince;
                Jobs = Jobs.AllHolding(_mass.ArmCount, HasCargo);
                if (Goal.Kind == GoalKind.Aboard) LostHold?.Invoke(heldFor);
            }
            if (now == ClaimantSituation.Holding) _holdingSince = Time.time;
            Decide(now);
        }

        /// <summary>SERVER: where it wants to be and how fast it can go, as the body understands it.</summary>
        private void TellBody()
        {
            _mass.TopSpeed = Mathf.Max(1f, Speed);
            switch (Goal.Kind)
            {
                case GoalKind.Aboard:
                    _mass.ServerSetGoal(Vehicle, Goal.Place, _vehicleBody);
                    break;
                case GoalKind.Beside:
                    _mass.ServerSetGoal(Vehicle, new Vector3(Goal.Place.x, _bounds.min.y, Goal.Place.z), null);
                    break;
                case GoalKind.Prey when Prey != null:
                    bool onTruck = Prey.IsSeated || IsOnVehicle(Prey.transform.position);
                    _mass.ServerSetGoal(Prey.transform, Vector3.up * ChestHeight, onTruck ? _vehicleBody : null);
                    break;
                case GoalKind.Den when den != null:
                    _mass.ServerSetGoal(den, Vector3.zero, null);
                    break;
            }
        }

        private bool IsOnVehicle(Vector3 world)
        {
            Vector3 local = Vehicle.InverseTransformPoint(world) - _bounds.center;
            return Mathf.Abs(local.x) < _bounds.extents.x && Mathf.Abs(local.z) < _bounds.extents.z;
        }

        /// <summary>
        /// How the vehicle moves where the creature is: the jolt that would throw it about, and the load on its holds.
        /// It follows one spot on the vehicle from last frame to this one, so its own movement doesn't count.
        /// </summary>
        private void FeelRide(float dt)
        {
            Matrix4x4 now = Vehicle.localToWorldMatrix;
            Vector3 velocity = (now.MultiplyPoint3x4(Here) - _vehicleBefore.MultiplyPoint3x4(Here)) / Time.deltaTime;
            _vehicleBefore = now;
            _jolt = velocity - _rideVelocity;
            _rideVelocity = velocity;
            if (_jolt.magnitude > 30f) _jolt = Vector3.zero;   // the vehicle was teleported
            _load = Vector3.Lerp(_load, new Vector3(_jolt.x, 0f, _jolt.z) / dt, 1f - Mathf.Exp(-12f * dt));
        }

        // ============================================================
        // WORK TENTACLES (every machine)
        // ============================================================

        /// <summary>
        /// Where a tentacle has to reach to do its job, or false if its job isn't work (it holds on, or it's slipped).
        /// Pull yanks at its strap, each tentacle in its own time; Carry takes the cargo by its side; Grab goes for the
        /// person it's after, at their chest.
        /// </summary>
        public bool WorkTarget(int tentacle, Vector3 root, out Vector3 point)
        {
            point = default;
            if (!_ready) return false;
            ArmJob job = Jobs[tentacle];
            switch (job.Kind)
            {
                case JobKind.Pull when cargo.IsFastened(job.Strap):
                    Vector3 strap = cargo.StrapPoint(job.Strap, root);
                    float yank = Mathf.Max(0f, Mathf.Sin(Time.time * (6f + tentacle) + tentacle * 2f));
                    point = strap + (root - strap).normalized * (PullReach * yank);
                    return true;
                case JobKind.Carry:
                    point = cargo.PointOn(new Vector3(tentacle % 2 == 0 ? -0.5f : 0.5f, 0f, 0f));
                    return true;
                case JobKind.Grab when Prey != null:
                    point = Prey.transform.position + Vector3.up * (Prey.IsSeated ? SeatedChestHeight : ChestHeight);
                    return true;
                default:
                    return false;
            }
        }

        // ============================================================
        // SERVER API
        // ============================================================

        /// <summary>SERVER: where it wants to be. Say it as often as you like: only changes are sent.</summary>
        public void ServerGo(ClaimantGoal goal)
        {
            if (!RequireServer()) return;
            Goal = goal;
        }

        /// <summary>SERVER: how fast it can go.</summary>
        public void ServerSetSpeed(float speed)
        {
            if (!RequireServer()) return;
            Speed = speed;
        }

        /// <summary>SERVER: give a tentacle a job.</summary>
        public void ServerSetJob(int arm, ArmJob job)
        {
            if (!RequireServer()) return;
            ClaimantJobs jobs = Jobs;
            jobs[arm] = job;
            Jobs = jobs;
        }

        /// <summary>SERVER: its holds are too tired to hold on (ClaimantMind decides): every one lets go, and it's flung clear.</summary>
        public void ServerLoseHold()
        {
            if (!RequireServer() || !IsHolding) return;
            Vector3 away = Vehicle.TransformDirection(new Vector3(Here.x, 0f, Here.z).normalized) * 4f + Vector3.up * 3f;
            _mass.ServerShakeOff(away);
        }

        /// <summary>SERVER: dead. It lets go of everything and lies where it falls, for good.</summary>
        public void ServerDie()
        {
            if (!RequireServer() || Situation == ClaimantSituation.Dead) return;
            _mass.ServerDie();
            Jobs = Jobs.AllHolding(_mass.ArmCount, false);
            Decide(ClaimantSituation.Dead);
        }

        /// <summary>A point on the vehicle (its space) its body could be at. The body finds its own way there.</summary>
        public Vector3 OnVehicle(Vector3 point) => point;
    }
}
