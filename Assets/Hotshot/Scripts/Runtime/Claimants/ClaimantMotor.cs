using System;
using UnityEngine;
using Hotshot.Characters;
using Hotshot.Core;
using Hotshot.Vehicles;
using Hotshot.World;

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
    ///   Work tentacles: where a Grab or Eat tentacle has to reach (WorkTarget), on every machine.
    ///   Eating: what it's eating (Meal), whether its tentacles have it (Dragging: every machine drags its own copy of
    ///   the food in), and how much it has eaten (Biomass).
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

        [Tooltip("What kind of claimant it is.")]
        [SerializeField] private ClaimantProfile profile;
        // The vehicle it hunts: given by whoever spawns it (ServerSetUp), and synced to the others (ClaimantMotor.Net.cs).
        private Vehicle _vehicle;
        private Vector3? _foodSpot;   // SERVER: where to stand for the food it's after (Feed); the others don't need it

        private ClaimantMass _mass;
        private Rigidbody _vehicleBody;
        private Bounds _bounds;
        private Vector3 _vehiclePosition, _vehicleVelocity, _rideVelocity, _jolt, _load;
        private Matrix4x4 _vehicleBefore;
        private float _holdingSince;
        private Vector3 _knotBefore;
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
        /// <summary>The person it's after, or null. The server decides (ClaimantMind).</summary>
        public CharacterRoot Prey { get; private set; }
        /// <summary>The fastest it can go right now. The server decides (ClaimantMind).</summary>
        public float Speed { get; private set; }
        /// <summary>The food it's working on, or null. The server decides (Feed).</summary>
        public Organic Meal { get; private set; }
        /// <summary>Its tentacles have hold of the Meal and are dragging it in. The server decides (Feed).</summary>
        public bool Dragging { get; private set; }
        /// <summary>How much it's made of: everything about its body follows from it (Profile.growth). The server decides.</summary>
        public float Biomass => IsServer || !IsSpawned ? ServerBiomass : _netBiomass.Value;
        private float ServerBiomass => _biomass > 0f ? _biomass : Profile.growth.startingBiomass;
        private float _biomass = -1f;   // -1: Starting Biomass, until it's set up or eats

        public LayerMask GroundLayers => Profile.movement.groundLayers;

        /// <summary>The vehicle it hunts. Null until it's set up and spawned.</summary>
        public Transform Vehicle => _ready ? _vehicle.transform : null;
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

        /// <summary>SERVER, before it spawns: the vehicle it hunts, and how big it is (biomass; 0 or less: Starting Biomass).</summary>
        public void ServerSetUp(Vehicle vehicle, float biomass = 0f)
        {
            if (IsSpawned)
            {
                Debug.LogError($"[ClaimantMotor] {name}: ServerSetUp has to come before it spawns.", this);
                return;
            }
            _vehicle = vehicle;
            if (biomass > 0f) _biomass = ClampBiomass(biomass);
        }

        private float ClampBiomass(float biomass) =>
            Mathf.Clamp(biomass, Profile.growth.minBiomass, Profile.growth.maxBiomass);

        private void Awake()
        {
            _mass = GetComponent<ClaimantMass>();
            _mass.Torn += arm => HandTorn?.Invoke(arm);
        }

        /// <summary>Spawned: everything it needs from the scene.</summary>
        private void Begin()
        {
            if (_vehicle == null)
            {
                Debug.LogError($"[ClaimantMotor] {name}: no Vehicle (ServerSetUp before spawning it), so there's nothing for it to go after.", this);
                return;
            }
            _vehicleBody = _vehicle.Body;
            if (_vehicleBody == null)
            {
                Debug.LogError($"[ClaimantMotor] {name}: the vehicle '{_vehicle.name}' has no Rigidbody.", this);
                return;
            }

            Transform vehicle = _vehicle.transform;
            _bounds = MeasureBounds(vehicle);
            _vehiclePosition = vehicle.position;
            _vehicleBefore = vehicle.localToWorldMatrix;
            Here = vehicle.InverseTransformPoint(transform.position);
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
                Jobs = Jobs.AllHolding(_mass.ArmCount);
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
                case GoalKind.Food when _foodSpot.HasValue:
                    _mass.ServerSetGoal(null, _foodSpot.Value, null);
                    break;
                case GoalKind.Prey when Prey != null:
                    bool onTruck = Prey.IsSeated || IsOnVehicle(Prey.transform.position);
                    _mass.ServerSetGoal(Prey.transform, Vector3.up * ChestHeight, onTruck ? _vehicleBody : null);
                    break;
            }
        }

        /// <summary>This point (world) is over the vehicle's footprint.</summary>
        public bool IsOnVehicle(Vector3 world)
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
        /// Grab goes for the person it's after, at their chest.
        /// </summary>
        public bool WorkTarget(int tentacle, Vector3 root, out Vector3 point)
        {
            point = default;
            if (!_ready) return false;
            switch (Jobs[tentacle].Kind)
            {
                case JobKind.Eat when Meal != null:
                    point = Meal.Center;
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

        /// <summary>SERVER: where to stand (world) for the food it's after (with ClaimantGoal.Food), or null.</summary>
        public void ServerSetFoodSpot(Vector3? spot)
        {
            if (!RequireServer()) return;
            _foodSpot = spot;
        }

        /// <summary>SERVER: the food it's working on (null: none), and whether its tentacles have hold of it.</summary>
        public void ServerSetMeal(Organic meal, bool dragging)
        {
            if (!RequireServer()) return;
            Meal = meal;
            Dragging = meal != null && dragging;
            PublishMeal();
        }

        /// <summary>SERVER: it has gained (eaten) or lost (cut off) this much. Kept within Min and Max Biomass.</summary>
        public void ServerAddBiomass(float amount)
        {
            if (!RequireServer()) return;
            _biomass = ClampBiomass(ServerBiomass + amount);
        }

        /// <summary>
        /// Every machine: food its tentacles have hold of is dragged toward its knot, by the food's center, so the rest of
        /// it trails behind. Each machine drags its own copy (only who's eating what is synced), like the body itself.
        /// On the server the claimant feels the same pull back: a heavy body anchors it, and it has to brace to reel it in.
        /// </summary>
        private void FixedUpdate()
        {
            if (!IsSpawned || !_ready) return;
            Vector3 knot = _mass.transform.position;
            Vector3 knotVelocity = (knot - _knotBefore) / Time.fixedDeltaTime;   // the same way on every machine
            _knotBefore = knot;
            if (!Dragging || Meal == null || knotVelocity.magnitude > 80f) return;   // a jump: placed, not moved
            Rigidbody food = Meal.CenterBody;
            if (food == null || food.isKinematic) return;   // Organic reports a missing body

            const float Stiffness = 25f, Damping = 10f;   // critically damped: it comes in without bouncing
            Vector3 wanted = (knot - food.position) * Stiffness + (knotVelocity - food.linearVelocity) * Damping;   // m/s²
            Vector3 force = Vector3.ClampMagnitude(wanted * Meal.TotalMass, Profile.eating.foodDragForce);   // N
            food.AddForce(force, ForceMode.Force);
            if (IsServer && _mass.Body != null && !_mass.Body.isKinematic) _mass.Body.AddForce(-force, ForceMode.Force);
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
            Jobs = Jobs.AllHolding(_mass.ArmCount);
            Decide(ClaimantSituation.Dead);
        }

        /// <summary>A point on the vehicle (its space) its body could be at. The body finds its own way there.</summary>
        public Vector3 OnVehicle(Vector3 point) => point;
    }
}
