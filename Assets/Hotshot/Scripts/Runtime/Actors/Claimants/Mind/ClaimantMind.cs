using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// It feels a few things, wants whatever matters most right now, and its tentacles do whatever they can about it.
    ///
    ///   Feelings (hunger, fear), Temper (a grudge against each person) and Wounds (pain): what has happened to it.
    ///   Urges: what it could want. Each says how much, from those, without knowing about the others.
    ///   Tentacles: what each tentacle is for. Enough to hold on, and the rest on what it wants most.
    ///   Routes: how to get to things.
    ///
    /// Update is the whole of it. Nothing here knows what any particular urge does: what it looks like it's doing
    /// (stalking, hunting, sulking, running for it) is only ever the strongest urge getting its way.
    ///
    /// Leave it unticked: the motor switches it on, on the server only.
    /// </summary>
    [RequireComponent(typeof(ClaimantMotor), typeof(ClaimantMass), typeof(ClaimantWounds))]
    public sealed class ClaimantMind : MonoBehaviour
    {
        private const float LeftBehind = 12f;      // m from the middle of the truck: it's getting away
        private const float MissedGrab = 0.5f;     // s: held on for less than this, it never really got on

        [SerializeField] private ClaimantFeelings feelings = new();   // serialized only to show in the Inspector; the claimant view shows more

        private ClaimantUrge[] _urges;
        private float[] _wants;
        private bool _wasHolding;
        private float _nextThought;
        private Hotshot.World.Elements _elements;

        public ClaimantProfile Profile { get; private set; }
        public ClaimantMotor Motor { get; private set; }
        /// <summary>How much it's made of, and the food it's taking in.</summary>
        public ClaimantBiomass Biomass { get; private set; }
        /// <summary>Its body: the knot and its tentacles.</summary>
        public ClaimantMass Body { get; private set; }
        public ClaimantWounds Wounds { get; private set; }
        public ClaimantFeelings Feelings => feelings;
        public ClaimantTemper Temper { get; private set; }
        public ClaimantTentacleWork Tentacles { get; private set; }
        public ClaimantRoutes Routes { get; private set; }
        public ClaimantSenses Senses { get; private set; }
        public ClaimantGrowth Growth { get; private set; }
        /// <summary>Who it is: intelligence and aggression, rolled when it spawns.</summary>
        public ClaimantTraits Traits { get; private set; }

        /// <summary>Everything it could want, and how much it wanted each when it last chose (for the debug readout).</summary>
        public int UrgeCount => _urges.Length;
        public string UrgeName(int i) => _urges[i].GetType().Name;
        public float WantOf(int i) => _wants[i];

        /// <summary>What it wants most right now.</summary>
        public ClaimantUrge Current { get; private set; }
        /// <summary>This frame it reconsiders what its tentacles do and where to climb. Every Think Interval, and whenever it
        /// wants something new.</summary>
        public bool IsThinking { get; private set; }

        private void Awake()
        {
            Motor = GetComponent<ClaimantMotor>();
            Body = GetComponent<ClaimantMass>();
            Biomass = GetComponent<ClaimantBiomass>();
            Wounds = GetComponent<ClaimantWounds>();
            Profile = Motor.Profile;
            _elements = GetComponent<Hotshot.World.Elements>();   // missing: Elements.Of says so

            feelings.Begin(Profile);
            Temper = new ClaimantTemper(Profile);
            Tentacles = new ClaimantTentacleWork(this);
            Routes = new ClaimantRoutes(this);
            Senses = new ClaimantSenses(this);
            Growth = new ClaimantGrowth(this);
            Traits = new ClaimantTraits(this);

            // Everything it could want. Add to this to teach it something new.
            _urges = new ClaimantUrge[] { new Stalk(this), new Feed(this), new Fight(this), new Flee(this) };
            _wants = new float[_urges.Length];
        }

        private void OnEnable()
        {
            if (Wounds == null)
            {
                Debug.LogError($"[ClaimantMind] {name}: no ClaimantWounds, so it won't do anything.", this);
                enabled = false;
                return;
            }
            Wounds.HurtBy += OnHurt;
            Wounds.TentacleHurt += Tentacles.Hurt;
            Wounds.TentacleLost += Tentacles.Lost;
            Wounds.TentacleLost += Growth.Lost;
            Motor.TentacleTorn += Tentacles.Torn;
            Motor.LostHold += OnLostHold;
            Body.Speared += OnSpeared;
        }

        private void OnDisable()
        {
            if (Wounds == null) return;
            Wounds.HurtBy -= OnHurt;
            Wounds.TentacleHurt -= Tentacles.Hurt;
            Wounds.TentacleLost -= Tentacles.Lost;
            Wounds.TentacleLost -= Growth.Lost;
            Motor.TentacleTorn -= Tentacles.Torn;
            Motor.LostHold -= OnLostHold;
            Body.Speared -= OnSpeared;
        }

        private void Update()
        {
            if (Wounds.IsDead)
            {
                Die();
                return;
            }
            if (Body.IsDown)
            {
                KnockedOut();
                return;
            }
            if (Motor.Vehicle == null) return;   // nothing to go after (the motor reports it). It can still die and be knocked down
            float dt = Time.deltaTime;

            // What has happened.
            if (Motor.IsHolding && !_wasHolding) Landed();
            _wasHolding = Motor.IsHolding;
            if (!Tentacles.HoldOn(dt)) Motor.ServerLoseHold();   // too tired to hold on: thrown clear (OnLostHold)

            // How it feels about it.
            feelings.Tick(gettingAway: Motor.OnGround && Distance > LeftBehind, dt);
            if (_elements != null && _elements.IsBurning) feelings.Frightened(Profile.mood.fearFromFire * dt);
            Senses.Tick();
            Temper.Tick(Motor.Here, Motor.IsHolding, dt);
            Routes.Tick(dt);
            Growth.Tick(dt);

            // What it wants, and what it does about that.
            IsThinking = Time.time >= _nextThought;
            Choose();
            if (IsThinking) _nextThought = Time.time + Profile.mood.thinkInterval;
            Current.Act(dt);
            if (IsThinking) Tentacles.Think(Current);
            Motor.ServerSetSpeed(RunningSpeed);
            Motor.ServerSetMood(new ClaimantMood(MoodKind, feelings.Hunger, feelings.Fear));

        }

        /// <summary>What it's up to, as its looks show it.</summary>
        private ClaimantMoodKind MoodKind => Current switch
        {
            Feed feed => feed.IsEating ? ClaimantMoodKind.Eating : ClaimantMoodKind.Feeding,
            Fight => ClaimantMoodKind.Fighting,
            Flee => ClaimantMoodKind.Fleeing,
            Stalk => ClaimantMoodKind.Stalking,
            _ => ClaimantMoodKind.Calm,
        };

        private void LateUpdate()
        {
            if (Motor.Vehicle != null) Temper.Look(Senses.People, Motor.Vehicle, Motor.Bounds);
        }

        /// <summary>The strongest urge gets its way.</summary>
        private void Choose()
        {
            ClaimantUrge strongest = null;
            float most = float.MinValue;
            for (int i = 0; i < _urges.Length; i++)
            {
                _wants[i] = _urges[i].Want();
                // Stubborn only about what it still wants: an urge that wants nothing has nothing to act on.
                float want = _wants[i] + (_urges[i] == Current && _wants[i] > 0f ? ClaimantUrge.Weights.Stubbornness : 0f);
                if (want <= most) continue;
                most = want;
                strongest = _urges[i];
            }
            if (strongest == Current) return;

            Current?.End();
            Tentacles.DropWork();
            Current = strongest;
            Current.Begin();
            IsThinking = true;
        }

        // ============================================================
        // THINGS THAT HAPPEN TO IT
        // ============================================================

        private void OnHurt(Transform attacker, float damage)
        {
            feelings.Hurt(damage / Wounds.MaxHealth);
            Temper.Shot(attacker, damage);
        }

        /// <summary>Who did it is blamed for the damage (OnHurt).</summary>
        private void OnSpeared() => feelings.Frightened(Profile.mood.fearFromSpear);

        private void Landed()
        {
            Tentacles.Landed();
            Current?.Landed();
            _nextThought = 0f;
        }

        /// <summary>
        /// Nothing is holding any more: torn off, shaken off or too tired. Whatever it has in its other tentacles goes with it.
        /// A tentacle that caught the truck for a moment and lost it isn't being thrown off: it never really got on.
        /// </summary>
        private void OnLostHold(float heldFor)
        {
            if (heldFor < MissedGrab) return;
            feelings.Failed();
            Temper.ThrownOff();
            Tentacles.LearnFromFall();

            // That didn't work: whatever it was after has to win it over again.
            Current?.End();
            Current = null;
        }

        /// <summary>
        /// Down (stunned, frozen, dragged off by a spear): it drops what it was doing and feels, wants and does nothing until
        /// it's up again (its body is limp: ClaimantMass.State.cs). Then it chooses afresh.
        /// </summary>
        private void KnockedOut()
        {
            _wasHolding = false;
            if (Current == null) return;
            Current.End();
            Current = null;
            Tentacles.DropWork();
            Motor.ServerSetMood(new ClaimantMood(MoodKind, feelings.Hunger, feelings.Fear));   // calm: nothing on its mind
        }

        /// <summary>It drops everything, and there's nothing left to decide.</summary>
        private void Die()
        {
            Current?.End();
            Motor.ServerDie();
            Current = null;
            enabled = false;
        }

        // ============================================================
        // HELPERS
        // ============================================================

        /// <summary>As fast as its hunger, size and wounds let it, and much slower while it's absorbing food.</summary>
        private float RunningSpeed
        {
            get
            {
                ClaimantProfile.Movement movement = Profile.movement;
                float speed = Mathf.Lerp(movement.calmTopSpeed, movement.desperateTopSpeed, feelings.Hunger);
                float bySize = Profile.growth.speedBonusFromSize;
                speed *= 1f - bySize + bySize * Body.Scale;
                speed *= 1f - movement.woundedSlowdown * (1f - Wounds.Fitness);
                return Current is Feed { IsEating: true } ? speed * Profile.eating.speedWhileAbsorbing : speed;
            }
        }

        /// <summary>How far it is from the middle of the truck (m).</summary>
        private float Distance => new Vector2(Motor.Here.x, Motor.Here.z).magnitude;
    }
}
