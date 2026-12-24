using UnityEngine;
using Unity.Netcode;
using Hotshot.Core;
using Hotshot.Interaction;
using Hotshot.World;

namespace Hotshot.Claimants
{
    /// <summary>
    /// The claimant's body: a small knot and a ring of tentacles. It can only move through a tentacle that's holding
    /// something, and tentacles only pull (claude/claimant-tentacle-mass.md):
    ///
    ///   ClaimantMass.Ropes.cs  each holding tentacle is a rope; all it decides is how long each rope is.
    ///   ClaimantMass.Holds.cs  which holds to take and when to let go.
    ///   ClaimantMass.Speared.cs  dragged off and nailed by a spear (the Longinus).
    ///   ClaimantMass.Looks.cs  the knot's lumps and the tentacles' chains.
    ///
    ///   ClaimantMass.Net.cs    the server simulates it; the others play its body and holds back.
    ///
    /// The knot is a real physics body (a sphere on the Ragdoll layer: it hits the world and vehicles, not people or
    /// bullets). It doesn't turn: only where it is matters.
    ///
    /// The mind drives it through the ClaimantMotor beside it: where to be, what each tentacle is for (Hold tentacles
    /// hold on; Grab ones reach for their work), how fast it can go. All its tuning is in the claimant's
    /// Profile (build: its size at scale 1; tentacles: read as it goes, so it can be changed while it plays).
    ///
    /// It grows (ClaimantMass.Growth.cs): its size follows its biomass (ClaimantBiomass), worked out the same on
    /// every machine. It's built with every tentacle it could ever have (16); the ones it hasn't grown, or has lost,
    /// have the Severed job and aren't there. Grown back, they come out of the knot over Tentacle Regrow Time.
    /// </summary>
    [DefaultExecutionOrder(-10)]   // Awake: its hitbox has to be there before Health looks for it
    [DisallowMultipleComponent]
    public sealed partial class ClaimantMass : NetBehaviour, Hotshot.Combat.IHitReactor, IWorldBody
    {
        private const string PhysicsLayer = "Ragdoll";

        // ---- Tuning: all in the claimant's Profile (build, tentacles) ----
        private ClaimantProfile.Body Shape => _motor.Profile.body;
        private ClaimantProfile.Movement Pulling => _motor.Profile.movement;
        private float mass => Shape.knotMass;
        /// <summary>The knot's radius (m), at its size now.</summary>
        public float Radius => Shape.knotRadius * Scale;
        /// <summary>Every tentacle it could have: it's built with them all, grown or not.</summary>
        private const int count = ClaimantJobs.Most;
        private float length => Shape.tentacleLength;
        private float uneven => Shape.tentacleLengthVariation;
        private float thickness => Shape.tentacleThickness;
        private Material material => Shape.material;
        private float looseness => Shape.knotWobble;
        private float strength => Pulling.pullPerTentacle;
        private float reelSpeed => Pulling.reelInSpeed;
        private float pump => Pulling.stuckSwingPump;
        private float give => Pulling.ropeStretch;
        private float ropeDamping => Pulling.ropeBounceDamping;
        private float mostPull => Pulling.maxTotalPull;
        private float settle => Pulling.swingBraking;
        private float strikeSpeed => Pulling.tentacleStrikeSpeed;
        private int maxMoving => Pulling.tentaclesReachingAtOnce;
        /// <summary>It won't reel in faster than this toward a hold: its top speed right now (the mind sets it).</summary>
        public float TopSpeed { get; set; } = 30f;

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

        /// <summary>How many tentacles it's built with: every one it could ever grow (grown or not, cut off or not).</summary>
        public int TentacleSlots => count;
        public Vector3 RootOf(int tentacle) => RootOf(_tentacles[tentacle], transform.position);
        public float LengthOf(int tentacle) => _tentacles[tentacle].Length;
        /// <summary>
        /// SERVER: the tentacle is touching what its job needs: holding on (Hold), or within reach of
        /// the person it's after (Grab).
        /// </summary>
        public bool IsTouching(int tentacle) => tentacle < _touching.Length && _touching[tentacle];
        /// <summary>Tentacles holding on to this body (not ones nailed to it).</summary>
        public int HoldsOn(Rigidbody body)
        {
            int n = 0;
            foreach (ClaimantTentacle tentacle in _tentacles)
                if (tentacle.Now == ClaimantTentacle.State.Holding && !tentacle.Nailed && body != null && tentacle.HoldBody == body) n++;
            return n;
        }
        /// <summary>Which tentacle this hitbox is on. False for the knot.</summary>
        public bool TryFindTentacle(Hotshot.Combat.Hitbox hitbox, out int tentacle)
        {
            for (tentacle = 0; tentacle < _parts.GetLength(0); tentacle++)
                for (int p = 0; p < _parts.GetLength(1); p++)
                    if (hitbox != null && _parts[tentacle, p].Hitbox == hitbox) return true;
            tentacle = -1;
            return false;
        }

        private Rigidbody _rb;
        private SphereCollider _shape;
        private Pickup _pickup;
        private ClaimantMotor _motor;        // the mind's front door, and where its Profile is
        private ClaimantBiomass _biomass;    // how much it is made of: its size follows it
        private ClaimantHitbox _hitbox;      // the knot
        private ClaimantHitbox[,] _parts = new ClaimantHitbox[0, 0];   // each tentacle's, root to tip
        private bool[] _severed = new bool[0];  // already dropped off (on this machine)
        private bool[] _touching = new bool[0];
        private bool _dead;
        private ClaimantTentacle[] _tentacles = new ClaimantTentacle[0];
        private bool _built;

        // Visuals only -- 
        private Quaternion _roll = Quaternion.identity;   // dead: how far the drawn body has rolled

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
            if (_built) 
                return;

            if (material == null) 
                Debug.LogError($"[ClaimantMass] {name}: no Material. It'll be drawn pink.", this);

            // The knot's body: the one on the prefab (the Pickup needs it there), configured here.
            if (!TryGetComponent(out _rb)) _rb = gameObject.AddComponent<Rigidbody>();
            _rb.mass = mass;
            _rb.isKinematic = !IsServer;   // the others place it where the server has it
            _rb.interpolation = IsServer ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;
            _rb.collisionDetectionMode = IsServer ? CollisionDetectionMode.ContinuousDynamic : CollisionDetectionMode.ContinuousSpeculative;
            _rb.constraints = RigidbodyConstraints.FreezeRotation;
            _rb.linearDamping = 0f;

            // The knot's collider is on a layer that hits the world and vehicles, but not people or bullets. It doesn't turn.
            var shape = new GameObject("Physics");
            shape.transform.SetParent(transform, false);
            int layer = LayerMask.NameToLayer(PhysicsLayer);
            if (layer >= 0) shape.layer = layer;
            else Debug.LogError($"[ClaimantMass] {name}: no '{PhysicsLayer}' layer, so it will hit people too.", this);
            Scale = _motor.Profile.growth.Scale(_biomass.Amount);
            _shape = shape.AddComponent<SphereCollider>();
            _shape.radius = Radius;
            _shape.sharedMaterial = new PhysicsMaterial("Claimant")
            {
                dynamicFriction = 0.2f, staticFriction = 0.2f, bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Minimum, bounceCombine = PhysicsMaterialCombine.Minimum,
            };

            _elements = GetComponent<Hotshot.World.Elements>();   // missing: Elements.Of says so

            // Build the knot's lumps and the tentacles' chains (ClaimantMass.Looks.cs).
            BuildLooks();

            // Every machine builds the same tentacles: the lengths come from its network id, not chance.
            var dice = new System.Random((int)(NetworkObjectId * 7919UL + 13UL));
            float Roll(float spread) => 1f + spread * (float)(dice.NextDouble() * 2.0 - 1.0);
            _tentacles = new ClaimantTentacle[count];
            for (int i = 0; i < count; i++)
            {
                // Spread evenly over a sphere (a Fibonacci spiral), each a different length. Tentacle i sits at spiral
                // place Spread(i), so however many it has grown (always the first few), they're spread all round.
                int place = Spread(i);
                float y = 1f - 2f * (place + 0.5f) / count, ring = Mathf.Sqrt(1f - y * y), turn = place * 2.39996f;
                Vector3 root = new(Mathf.Cos(turn) * ring, y, Mathf.Sin(turn) * ring);
                _tentacles[i] = new ClaimantTentacle(root, length * Roll(uneven), thickness * Roll(0.2f), _looks, _bodyMaterial);
            }
            _sent = new NetHold[count];
            _nails = new TentacleNail[count];
            _touching = new bool[count];
            _severed = new bool[count];

            // Build the knot's lumps and the tentacles' chains (ClaimantMass.Looks.cs).
            BuildGrowth();
            foreach (ClaimantTentacle tentacle in _tentacles)   // laid out once, so the first reach starts from its tip
                tentacle.Draw(RootOf(tentacle, transform.position), null, Vector3.zero, 0f);

            // Flag that it's built, so the server can simulate it and the others play it back.
            _built = true;
        }

        private void Awake()
        {
            _motor = GetComponent<ClaimantMotor>();
            _biomass = GetComponent<ClaimantBiomass>();
            _pickup = GetComponent<Pickup>();

            if (_motor == null)
            {
                Debug.LogError($"[ClaimantMass] {name}: no ClaimantMotor beside it, so it has no Profile and no mind. Disabled.", this);
                enabled = false;
                return;
            }

            // Hitboxes now (Health finds them in its Awake): the knot, and a few along each tentacle.
            if (!TryGetComponent(out Hotshot.Combat.Health _))
                return;

            _hitbox = new ClaimantHitbox(transform, "Hitbox", Radius * 1.3f);
            _parts = new ClaimantHitbox[count, PartRadii.Length];

            for (int i = 0; i < count; i++)
                for (int p = 0; p < PartRadii.Length; p++)
                    _parts[i, p] = new ClaimantHitbox(transform, $"Tentacle {i + 1} hitbox {p + 1}", PartRadii[p],
                                                      Hotshot.Combat.Hitbox.BodyPart.Tentacle);
        }

        // A tentacle's hitboxes: how big each is (m, a bit kinder than it looks), root to tip, and the chain points
        // each spans.
        private static readonly float[] PartRadii = { 0.16f, 0.13f, 0.1f };
        private static readonly int[] PartEnds = { 0, 4, 8, ClaimantTentacle.Nodes - 1 };

        /// <summary>What this tentacle is for: with no mind, every one holds on.</summary>
        private JobKind JobOf(int tentacle) => _motor != null ? _motor.Jobs[tentacle].Kind : JobKind.Hold;

        /// <summary>SERVER: dead. Every tentacle lets go, for good, and the body drags to a stop.</summary>
        public void ServerDie()
        {
            if (!RequireServer()) return;
            _dead = true;
            for (int i = 0; i < _nails.Length; i++) Unnail(i);
            foreach (ClaimantTentacle tentacle in _tentacles) tentacle.LetGo(float.MaxValue);
            _ice.Thaw();   // or thawing later would put back the grip it had alive

            // Alive it glides (low friction suits the rope pulls); dead it's a heavy lump that skids to a stop.
            _shape.sharedMaterial = new PhysicsMaterial("Claimant (dead)")
            {
                dynamicFriction = 1f,
                staticFriction = 1f,
                bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Maximum,
                bounceCombine = PhysicsMaterialCombine.Minimum,
            };
            _rb.linearDamping = 0.5f;
        }

        public override void OnDestroy()
        {
            foreach (ClaimantTentacle tentacle in _tentacles) tentacle.Destroy();
            _blob?.Destroy();
            if (_bodyMaterial != null) Destroy(_bodyMaterial);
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

        // ============================================================
        // BEING HIT (IHitReactor)
        // ============================================================

        public Hotshot.Combat.SurfaceFx HitFx => _motor != null ? _motor.Profile.wounds.hitFx : null;

        /// <summary>
        /// EVERY MACHINE, looks: a hit shoves the knot's lumps (they spring back) and whips the tentacles near it.
        /// </summary>
        public void Flinch(Vector3 point, Vector3 direction, float strength)
        {
            if (!_built || _motor == null || direction.sqrMagnitude < 1e-6f) return;
            ClaimantProfile.Wounds wounds = _motor.Profile.wounds;
            float s = Mathf.Min(strength, 3f);
            Vector3 d = direction.normalized;

            if (_lumpVelocity != null)
                for (int i = 0; i < _lumpVelocity.Length; i++) _lumpVelocity[i] += d * (wounds.knotFlinch * s);
            foreach (ClaimantTentacle tentacle in _tentacles)
                tentacle.Kick(point, d * (wounds.tentacleFlinch * s), wounds.flinchReach * Scale);
        }

        // ============================================================
        // BEING PUSHED (IWorldBody)
        // ============================================================

        private PushMeter _pushed;

        /// <summary>Its mass at its size now (kg). Worked out, so it's right on every machine.</summary>
        public float Mass => mass * Scale * Scale * Scale;

        public Vector3 Center => transform.position;

        public Vector3 Velocity => _built ? _rb.linearVelocity : Vector3.zero;

        /// <summary>Nothing: the knot doesn't turn.</summary>
        public void ServerSpin(Vector3 change) { }

        /// <summary>
        /// SERVER: the knot takes the push (it doesn't turn, so where it lands doesn't matter), and its ropes pull back. A
        /// blast, or enough push at once (Clinging, Shake Off Speed), tears off every hold, so it has to come back. To
        /// become a real knockdown like the characters'.
        /// </summary>
        public void ServerPush(Vector3 push, Vector3 point, ForceMode mode, bool knockDown = false)
        {
            if (!_built || !RequireServer()) return;
            Vector3 speed = WorldBodies.VelocityChange(push, mode, Mass);
            if (!_dead && (knockDown || _pushed.Add(speed).magnitude >= _motor.Profile.clinging.shakeOffSpeed))
            {
                _pushed.Reset();
                ServerShakeOff(speed);
            }
            else _rb.AddForce(speed, ForceMode.VelocityChange);
        }

        private StunTimer _stun;

        /// <summary>
        /// Stunned (or frozen): every tentacle hangs limp (frozen: stays as it was), holding and pulling nothing, and its mind stands still (ClaimantMind). Every
        /// machine.
        /// </summary>
        public bool IsStunned => IsServer ? (_stun.IsOn || _frozen) && !_dead : _netStunned.Value;

        /// <summary>SERVER: stunned for this long: it lets go of everything on the next physics step (Think).</summary>
        public void ServerStun(float seconds)
        {
            if (!_built || !RequireServer() || _dead) return;
            _stun.Stun(seconds);
        }

        private readonly FrozenBodies _ice = new();
        private Hotshot.World.Elements _elements;
        private bool _frozen;   // server

        /// <summary>Frozen solid: drawn exactly as it was, not limp. Every machine.</summary>
        private bool IsFrozen => _elements != null && _elements.IsFrozen;

        /// <summary>SERVER: frozen: stunned until it thaws, and its body slides. Dead ones freeze too.</summary>
        public void ServerSetFrozen(bool frozen)
        {
            if (!_built || !RequireServer()) return;
            _frozen = frozen;
            if (frozen) _ice.Freeze(new[] { _rb }, new Collider[] { _shape });
            else _ice.Thaw();
        }

        private void FixedUpdate()
        {
            // SERVER: the server simulates it; the others play it back (ClaimantMass.Net.cs)
            if (!_built || !IsServer) 
                return;

            float dt = Time.fixedDeltaTime;
            FindWay();
            Think(dt);
            _effort = Vector3.zero;
            if (!_dead && !IsStunned && !IsDragged) 
                Pull(dt);
            Leash(dt);   // ClaimantMass.Speared.cs
            SendHolds();
            if (_netStunned.Value != IsStunned) _netStunned.Value = IsStunned;
        }

        /// <summary>Where a tentacle grows from on the knot (world, physics position).</summary>
        private Vector3 RootOf(ClaimantTentacle tentacle, Vector3 knot) => knot + tentacle.Root * (Radius * 0.8f);

        /// <summary>How fast what it's after is moving where the knot is.</summary>
        private Vector3 VehicleVelocity(Vector3 at) => _vehicle != null ? _vehicle.GetPointVelocity(at) : Vector3.zero;

        private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
    }
}
