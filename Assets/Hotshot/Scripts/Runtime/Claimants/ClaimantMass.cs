using UnityEngine;
using Unity.Netcode;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>
    /// The claimant's body: a small knot and a ring of tentacles. It can only move through a tentacle that's holding
    /// something, and tentacles only pull (claude/claimant-tentacle-mass.md):
    ///
    ///   ClaimantMass.Ropes.cs  each holding tentacle is a rope; all it decides is how long each rope is.
    ///   ClaimantMass.Holds.cs  which holds to take and when to let go.
    ///   ClaimantMass.Looks.cs  the knot's lumps and the tentacles' chains.
    ///
    ///   ClaimantMass.Net.cs    the server simulates it; the others play its body and holds back.
    ///
    /// The knot is a real physics body (a sphere on the Ragdoll layer: it hits the world and vehicles, not people or
    /// bullets). It doesn't turn: only where it is matters.
    ///
    /// With a ClaimantMotor beside it (the claimant), the mind drives it through the motor: where to be, what each
    /// tentacle is for (Hold tentacles hold on; Pull, Carry and Grab ones reach for their work), how fast it can go.
    /// On its own (Prefabs/ClaimantMass, the test keys in Spikes/ClaimantMassTestSpawner) every tentacle holds and it
    /// wants whatever ServerSetGoal says. Tuning is here for now, to change in the Inspector while it plays.
    /// </summary>
    [DefaultExecutionOrder(-10)]   // Awake: its hitbox has to be there before Health looks for it
    [DisallowMultipleComponent]
    public sealed partial class ClaimantMass : NetBehaviour
    {
        private const string PhysicsLayer = "Ragdoll";

        [Header("Knot (read when built)")]
        [Unit("kg")][Min(1f)] public float mass = 60f;
        [Unit("m")][Min(0.05f)] public float radius = 0.32f;

        [Header("Tentacles (read when built)")]
        [Range(3, 16)] public int count = 10;
        [Unit("m")][Min(0.5f)] public float length = 2.8f;
        [Tooltip("How different the tentacles are in length: each is its share either side of Length.")]
        [Range(0f, 0.6f)] public float uneven = 0.35f;
        [Tooltip("Thickness at the root.")]
        [Unit("m")][Min(0.01f)] public float thickness = 0.12f;

        [Header("Pulling")]
        [Tooltip("How hard one tentacle can pull, as a multiple of the whole creature's weight.")]
        [Min(0f)] public float strength = 2.4f;
        [Tooltip("How fast a useful tentacle reels in, on top of keeping up with how fast it's already closing in.")]
        [Unit("m/s")][Min(0f)] public float reelSpeed = 14f;
        [Tooltip("It won't reel in faster than this toward a hold: its top speed.")]
        [Unit("m/s")][Min(1f)] public float topSpeed = 30f;
        [Tooltip("Stuck, how much its ropes pump (shorter as it sweeps past, longer at the ends of its swing).")]
        [Range(0f, 0.4f)] public float pump = 0.15f;

        [Header("Reaching")]
        [Tooltip("How fast a tentacle strikes at a new hold, on top of how fast it's moving past it.")]
        [Unit("m/s")][Min(0.5f)] public float handSpeed = 14f;
        [Tooltip("Tentacles reaching at once while it has a steady hold.")]
        [Range(1, 8)] public int maxMoving = 3;

        [Header("Looks (read when built)")]
        public Material material;
        [Range(0f, 1f)] public float looseness = 0.5f;

        // ---- Readout ----
        /// <summary>Tentacles holding something.</summary>
        public int Holding { get; private set; }
        /// <summary>Tentacles holding what it's after.</summary>
        public int HoldingVehicle { get; private set; }
        /// <summary>Tentacles on their way to a hold.</summary>
        public int Moving { get; private set; }
        /// <summary>Seconds it has been stuck: not moving relative to what it's after, and not there.</summary>
        public float Stuck { get; private set; }
        /// <summary>How fast it's moving relative to what it's after (m/s).</summary>
        public float RelativeSpeed { get; private set; }
        /// <summary>The ground is right under its knot.</summary>
        public bool Grounded { get; private set; }
        /// <summary>Within Arriving of where it wants to be.</summary>
        public bool Arrived { get; private set; }

        /// <summary>SERVER: a tentacle was torn off its hold.</summary>
        public event System.Action<int> Torn;

        /// <summary>How many tentacles it's built with (all of them, cut off or not).</summary>
        public int ArmCount => count;
        public Vector3 RootOf(int tentacle) => RootOf(_tentacles[tentacle], transform.position);
        public float LengthOf(int tentacle) => _tentacles[tentacle].Length;
        /// <summary>
        /// SERVER: the tentacle is touching what its job needs: holding on (Hold), or within reach of its strap, the
        /// cargo or the person it's after (Pull, Carry, Grab).
        /// </summary>
        public bool IsTouching(int tentacle) => tentacle < _touching.Length && _touching[tentacle];
        /// <summary>Tentacles holding on to this body.</summary>
        public int HoldsOn(Rigidbody body)
        {
            int n = 0;
            foreach (ClaimantTentacle tentacle in _tentacles)
                if (tentacle.Now == ClaimantTentacle.State.Holding && body != null && tentacle.HoldBody == body) n++;
            return n;
        }
        /// <summary>Which tentacle this hitbox is on. False for the knot.</summary>
        public bool TryFindArm(Hotshot.Combat.Hitbox hitbox, out int tentacle)
        {
            for (tentacle = 0; tentacle < _parts.GetLength(0); tentacle++)
                for (int p = 0; p < _parts.GetLength(1); p++)
                    if (hitbox != null && _parts[tentacle, p].Hitbox == hitbox) return true;
            tentacle = -1;
            return false;
        }

        private Rigidbody _rb;
        private SphereCollider _shape;
        private ClaimantMotor _motor;        // the mind's front door, or null on its own
        private ClaimantHitbox _hitbox;      // the knot
        private ClaimantHitbox[,] _parts = new ClaimantHitbox[0, 0];   // each tentacle's, root to tip
        private bool[] _severed = new bool[0];  // already dropped off (on this machine)
        private bool[] _touching = new bool[0];
        private bool _dead;
        private ClaimantTentacle[] _tentacles = new ClaimantTentacle[0];
        private bool _built;

        // What it wants: a point on something, and the vehicle it's on (its holds on that steady it).
        private Transform _goalOn;
        private Vector3 _goalLocal;
        private Rigidbody _vehicle;

        /// <summary>Where it wants to be (world).</summary>
        public Vector3 Goal => _goalOn != null ? _goalOn.TransformPoint(_goalLocal) : _goalLocal;
        public Rigidbody Body => _rb;

        /// <summary>SERVER: what it wants: this point on this transform (null: a world point), on this vehicle (or null).
        /// Before or after it spawns.</summary>
        public void ServerSetGoal(Transform on, Vector3 local, Rigidbody vehicle)
        {
            if (IsSpawned && !RequireServer()) return;
            _goalOn = on;
            _goalLocal = local;
            _vehicle = vehicle;
            if (IsSpawned) PublishVehicle();
        }

        /// <summary>Make it, from the fields above, when it spawns: the server simulates it, the others only draw it.</summary>
        private void Build()
        {
            if (_built) return;
            if (material == null) Debug.LogError($"[ClaimantMass] {name}: no Material. It'll be drawn pink.", this);

            _rb = gameObject.AddComponent<Rigidbody>();
            _rb.mass = mass;
            _rb.isKinematic = !IsServer;   // the others place it where the server has it
            _rb.interpolation = IsServer ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;
            _rb.collisionDetectionMode = IsServer ? CollisionDetectionMode.ContinuousDynamic : CollisionDetectionMode.ContinuousSpeculative;
            _rb.constraints = RigidbodyConstraints.FreezeRotation;
            _rb.linearDamping = 0f;

            var shape = new GameObject("Physics");
            shape.transform.SetParent(transform, false);
            int layer = LayerMask.NameToLayer(PhysicsLayer);
            if (layer >= 0) shape.layer = layer;
            else Debug.LogError($"[ClaimantMass] {name}: no '{PhysicsLayer}' layer, so it will hit people too.", this);
            _shape = shape.AddComponent<SphereCollider>();
            _shape.radius = radius;
            _shape.sharedMaterial = new PhysicsMaterial("Claimant")
            {
                dynamicFriction = 0.2f, staticFriction = 0.2f, bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Minimum, bounceCombine = PhysicsMaterialCombine.Minimum,
            };

            BuildLooks();
            // Every machine builds the same tentacles: the lengths come from its network id, not chance.
            var dice = new System.Random((int)(NetworkObjectId * 7919UL + 13UL));
            float Roll(float spread) => 1f + spread * (float)(dice.NextDouble() * 2.0 - 1.0);
            _tentacles = new ClaimantTentacle[count];
            for (int i = 0; i < count; i++)
            {
                // Spread evenly over a sphere (a Fibonacci spiral), each a different length.
                float y = 1f - 2f * (i + 0.5f) / count, ring = Mathf.Sqrt(1f - y * y), turn = i * 2.39996f;
                Vector3 root = new(Mathf.Cos(turn) * ring, y, Mathf.Sin(turn) * ring);
                _tentacles[i] = new ClaimantTentacle(root, length * Roll(uneven), thickness * Roll(0.2f), _looks, material);
            }
            _sent = new NetHold[count];
            _touching = new bool[count];
            _severed = new bool[count];
            foreach (ClaimantTentacle tentacle in _tentacles)   // laid out once, so the first reach starts from its tip
                tentacle.Draw(RootOf(tentacle, transform.position), null, Vector3.zero, 0f);
            _built = true;
        }

        private void Awake()
        {
            _motor = GetComponent<ClaimantMotor>();
            if (count > ClaimantJobs.Most)
            {
                Debug.LogError($"[ClaimantMass] {name}: {count} tentacles, but jobs fit {ClaimantJobs.Most}. Using {ClaimantJobs.Most}.", this);
                count = ClaimantJobs.Most;
            }
            // Hitboxes now (Health finds them in its Awake): the knot, and a few along each tentacle.
            if (!TryGetComponent(out Hotshot.Combat.Health _)) return;
            _hitbox = new ClaimantHitbox(transform, "Hitbox", radius * 1.3f);
            _parts = new ClaimantHitbox[count, PartRadii.Length];
            for (int i = 0; i < count; i++)
                for (int p = 0; p < PartRadii.Length; p++)
                    _parts[i, p] = new ClaimantHitbox(transform, $"Tentacle {i + 1} hitbox {p + 1}", PartRadii[p]);
        }

        // A tentacle's hitboxes: how big each is (m, a bit kinder than it looks), root to tip, and the chain points
        // each spans.
        private static readonly float[] PartRadii = { 0.16f, 0.13f, 0.1f };
        private static readonly int[] PartEnds = { 0, 4, 8, ClaimantTentacle.Nodes - 1 };

        /// <summary>What this tentacle is for: with no mind, every one holds on.</summary>
        private JobKind JobOf(int tentacle) => _motor != null ? _motor.Jobs[tentacle].Kind : JobKind.Hold;

        /// <summary>SERVER: dead. Every tentacle lets go, for good.</summary>
        public void ServerDie()
        {
            if (!RequireServer()) return;
            _dead = true;
            foreach (ClaimantTentacle tentacle in _tentacles) tentacle.LetGo(float.MaxValue);
        }

        public override void OnDestroy()
        {
            foreach (ClaimantTentacle tentacle in _tentacles) tentacle.Destroy();
            base.OnDestroy();
        }

        /// <summary>SERVER: every hold torn off at once, and thrown like this (m/s, added). It has to come back.</summary>
        public void ServerShakeOff(Vector3 push)
        {
            if (!_built || !RequireServer()) return;
            foreach (ClaimantTentacle tentacle in _tentacles) tentacle.LetGo(0.5f);
            _rb.linearVelocity += push;
            Stuck = 0f;
        }

        private void FixedUpdate()
        {
            if (!_built || !IsServer) return;   // the others play it back (ClaimantMass.Net.cs)
            float dt = Time.fixedDeltaTime;
            Think(dt);
            if (!_dead) Pull(dt);
            SendHolds();
        }

        /// <summary>Where a tentacle grows from on the knot (world, physics position).</summary>
        private Vector3 RootOf(ClaimantTentacle tentacle, Vector3 knot) => knot + tentacle.Root * (radius * 0.8f);

        /// <summary>How fast what it's after is moving where the knot is.</summary>
        private Vector3 VehicleVelocity(Vector3 at) => _vehicle != null ? _vehicle.GetPointVelocity(at) : Vector3.zero;

        private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
    }
}
