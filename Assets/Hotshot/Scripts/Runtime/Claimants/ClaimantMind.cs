using System;
using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// It feels a few things, wants whatever matters most right now, and its arms do whatever they can about it.
    ///
    ///   Feelings (hunger, fear), Temper (a grudge against each person) and Wounds (pain): what has happened to it.
    ///   Urges: what it could want. Each says how much, from those, without knowing about the others.
    ///   Hands: what each arm is for. Enough to hold on, and the rest on what it wants most.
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
        private const float Stubbornness = 0.1f;   // how much more it wants what it's already doing, so it doesn't dither
        private const float LeftBehind = 12f;      // m from the middle of the truck: it's getting away
        private const float MissedGrab = 0.5f;     // s: held on for less than this, it never really got on

        [SerializeField] private ClaimantFeelings feelings = new();

        [Serializable]
        private struct Reading
        {
            public string urge;
            [Range(0f, 2f)] public float want;
        }

        [Header("Readout (changing these does nothing)")]
        [SerializeField] private string wants;
        [SerializeField] private Reading[] urges;
        [SerializeField] private ClaimantSituation situation;
        [SerializeField] private GoalKind goal;
        [SerializeField] private int lessons;

        private ClaimantUrge[] _urges;
        private float[] _wants;
        private bool _wasHolding;
        private float _nextThought;

        public ClaimantProfile Profile { get; private set; }
        public ClaimantMotor Motor { get; private set; }
        /// <summary>Its body: the knot and its tentacles.</summary>
        public ClaimantMass Body { get; private set; }
        public ClaimantWounds Wounds { get; private set; }
        public ClaimantFeelings Feelings => feelings;
        public ClaimantTemper Temper { get; private set; }
        public ClaimantHands Hands { get; private set; }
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
        /// <summary>This frame it reconsiders what its arms do and where to climb. Every Think Interval, and whenever it
        /// wants something new.</summary>
        public bool IsThinking { get; private set; }

        private void Awake()
        {
            Motor = GetComponent<ClaimantMotor>();
            Body = GetComponent<ClaimantMass>();
            Wounds = GetComponent<ClaimantWounds>();
            Profile = Motor.Profile;

            feelings.Begin(Profile);
            Temper = new ClaimantTemper(Profile);
            Hands = new ClaimantHands(this);
            Routes = new ClaimantRoutes(this);
            Senses = new ClaimantSenses(this);
            Growth = new ClaimantGrowth(this);
            Traits = new ClaimantTraits(this);

            // Everything it could want. Add to this to teach it something new.
            _urges = new ClaimantUrge[] { new Stalk(this), new Feed(this), new Fight(this), new Flee(this) };
            _wants = new float[_urges.Length];
            urges = new Reading[_urges.Length];
            for (int i = 0; i < _urges.Length; i++) urges[i].urge = _urges[i].GetType().Name;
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
            Wounds.ArmHurt += Hands.Hurt;
            Wounds.ArmLost += Hands.Lost;
            Wounds.ArmLost += Growth.Lost;
            Motor.HandTorn += Hands.Torn;
            Motor.LostHold += OnLostHold;
        }

        private void OnDisable()
        {
            if (Wounds == null) return;
            Wounds.HurtBy -= OnHurt;
            Wounds.ArmHurt -= Hands.Hurt;
            Wounds.ArmLost -= Hands.Lost;
            Wounds.ArmLost -= Growth.Lost;
            Motor.HandTorn -= Hands.Torn;
            Motor.LostHold -= OnLostHold;
        }

        private void Update()
        {
            if (Motor.Vehicle == null) return;   // the motor reports it
            if (Wounds.IsDead)
            {
                Die();
                return;
            }
            float dt = Time.deltaTime;

            // What has happened.
            if (Motor.IsHolding && !_wasHolding) Landed();
            _wasHolding = Motor.IsHolding;
            if (!Hands.HoldOn(dt)) Motor.ServerLoseHold();   // too tired to hold on: thrown clear (OnLostHold)

            // How it feels about it.
            feelings.Tick(gettingAway: Motor.OnGround && Distance > LeftBehind, dt);
            Temper.Tick(Motor.Here, Motor.IsHolding, dt);
            Routes.Tick(dt);
            Growth.Tick(dt);

            // What it wants, and what it does about that.
            IsThinking = Time.time >= _nextThought;
            Choose();
            if (IsThinking) _nextThought = Time.time + Profile.mood.thinkInterval;
            Current.Act(dt);
            if (IsThinking) Hands.Think(Current);
            Motor.ServerSetSpeed(RunningSpeed);

            ShowReadout();
        }

        private void LateUpdate()
        {
            if (Motor.Vehicle != null) Temper.Look(Motor.Vehicle, Motor.Bounds);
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
                float want = _wants[i] + (_urges[i] == Current && _wants[i] > 0f ? Stubbornness : 0f);
                if (want <= most) continue;
                most = want;
                strongest = _urges[i];
            }
            if (strongest == Current) return;

            Current?.End();
            Hands.DropWork();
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

        private void Landed()
        {
            Hands.Landed();
            Current?.Landed();
            _nextThought = 0f;
        }

        /// <summary>
        /// Nothing is holding any more: torn off, shaken off or too tired. Whatever it has in its other hands goes with it.
        /// A hand that caught the truck for a moment and lost it isn't being thrown off: it never really got on.
        /// </summary>
        private void OnLostHold(float heldFor)
        {
            if (heldFor < MissedGrab) return;
            feelings.Failed();
            Temper.ThrownOff();
            Hands.LearnFromFall();

            // That didn't work: whatever it was after has to win it over again.
            Current?.End();
            Current = null;
        }

        /// <summary>It drops everything, and there's nothing left to decide.</summary>
        private void Die()
        {
            Current?.End();
            Motor.ServerDie();
            Current = null;
            ShowReadout();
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

        private void ShowReadout()
        {
            wants = Current != null ? Current.GetType().Name : "Nothing";
            for (int i = 0; i < _urges.Length; i++) urges[i].want = _wants[i];
            situation = Motor.Situation;
            goal = Motor.Goal.Kind;
            lessons = Hands.Lessons;
        }
    }
}
