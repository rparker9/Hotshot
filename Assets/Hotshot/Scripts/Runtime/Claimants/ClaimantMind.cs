using UnityEngine;
using Hotshot.Cargo;
using Hotshot.Characters;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Decides what the claimant does: when to leap, and what each arm is for. ClaimantMotor and ClaimantBody do it.
    ///
    /// It picks an opening anywhere around the truck and runs round to it. There, once the ride has been steady for
    /// long enough, it leaps onto whatever part of the truck is nearest, then climbs to the cargo. It's wary of where
    /// it was last thrown from. The more urgent it is, the less it cares about any of that.
    ///
    /// On the truck there's one rule. It keeps as many hands holding on as it thinks it needs, plus a few spare,
    /// and puts the rest to work. Feeling the truck throw it about makes it want more hands on; urgency makes it
    /// keep fewer spare. Hands that hold too much for too long tire and slip. Careful, desperate, clutching and
    /// shaken off are all just what that looks like from outside.
    ///
    /// Annoy it enough, or keep costing it the cargo (ClaimantTemper), and it drops what it's doing and goes after whoever
    /// did it, in the cab, on the bed or on foot: it grabs them and throws them. If that takes too long it cuts its losses and
    /// goes back to the cargo, more urgent than before.
    ///
    /// Once it has the cargo, that's all it cares about: it jumps off and runs for its den with it, and being thrown
    /// off or frightened doesn't make it let go. Only beating it does.
    ///
    /// Hurt badly enough in a short time (ClaimantWounds), it lets go, calms down and keeps its distance until the
    /// fright wears off. Beaten, it runs for good.
    ///
    /// Leave it unticked: the motor switches it on, on the server only.
    /// </summary>
    [RequireComponent(typeof(ClaimantMotor), typeof(ClaimantBody), typeof(ClaimantWounds))]
    public sealed class ClaimantMind : MonoBehaviour
    {
        private const float Commitment = 0.5f;     // s an arm sticks with a job, unless it's needed to hold on
        private const float SlipTime = 0.6f;       // s a slipped hand flails before it can grab again
        private const float FallDelay = 0.2f;      // s with nothing holding before it falls
        private const float LandingTime = 0.5f;    // s after landing before it can fall
        private const float Recovery = 0.15f;      // how fast a rested hand recovers (per second)
        private const float RunDistance = 2.2f;    // m out from the truck, running around it
        private const float ForgetTime = 60f;      // s for a bad memory to fade to about a third
        private const float StepAngle = 50f;       // degrees round the truck it runs at a time: further would cut the corners
        private const float HuntRange = 20f;          // m: someone on foot further off than this isn't worth it
        private const int GrabbingArms = 2;
        private const float WindowHeight = 1.7f;       // m
        private const float FallBackDistance = 14f;   // m out from the truck, keeping away from it
        private const float RetreatDistance = 70f;    // m out from the truck it heads for when it's beaten...
        private const float GoneDistance = 45f;       // ...and how far it gets before it's gone
        private const float LiftTime = 0.5f;          // s to get the cargo up before it jumps off with it
        private const float ArriveDistance = 5f;      // m from its den: it's got away
        private const float RetreatTime = 3f;         // s it's seen running, at least, before it's gone
        private const float LeftBehind = 12f;      // m from the middle of the truck: it's getting away
        private const float SoreSize = 4f;         // m around where it was thrown off that it's wary of
        private const int WorkDirections = 8;      // how many places around the cargo it considers
        private const float TiredAfterSlip = 0.5f; // a hand that slipped is already half tired when it grabs again

        [Header("Picking its moment")]
        [Tooltip("At its opening, it waits for the truck to be steady for this long before it leaps. Urgency cuts this short, down to nothing.")]
        [Unit("s")][SerializeField, Min(0f)] private float steadyTime = 2f;
        [Tooltip("The ride is steady while the truck is speeding up, braking and turning less hard than this. Urgency raises it.")]
        [Unit("m/s²")][SerializeField, Min(0f)] private float steadyLoad = 4f;
        [Tooltip("How much longer it waits near where it was last thrown off. 1 = twice as long.")]
        [SerializeField, Min(0f)] private float wariness = 2f;

        [Header("Running")]
        [Tooltip("How fast it runs when it isn't in a hurry.")]
        [Unit("m/s")][SerializeField, Min(1f)] private float calmSpeed = 24f;
        [Tooltip("How fast it runs when it's desperate.")]
        [Unit("m/s")][SerializeField, Min(1f)] private float desperateSpeed = 34f;

        [Tooltip("How much slower it is when it's nearly beaten. 0.4 = 40% slower. Lost arms and lost health count equally.")]
        [SerializeField, Range(0f, 1f)] private float slowedByWounds = 0.4f;

        [Tooltip("How fast it runs with the cargo, next to without it.")]
        [SerializeField, Range(0.1f, 1f)] private float speedWithCargo = 0.75f;

        [Header("Being shot")]
        [Tooltip("How much damage to one arm makes it lose its grip.")]
        [SerializeField, Min(1f)] private float slipDamage = 60f;
        [Tooltip("How much urgency it loses when it's frightened off.")]
        [SerializeField, Range(0f, 1f)] private float calmedByFright = 0.5f;

        [Header("Going after people")]
        [SerializeField] private ClaimantTemper temper = new();
        [Tooltip("How long one hand has to hold someone before it throws them. Two hands take half as long.")]
        [Unit("s")][SerializeField, Min(0f)] private float grabTime = 0.8f;
        [Tooltip("How long it tries before it cuts its losses.")]
        [Unit("s")][SerializeField, Min(1f)] private float giveUpAfter = 12f;
        [Tooltip("How much urgency giving up adds.")]
        [SerializeField, Range(0f, 1f)] private float urgencyPerGivingUp = 0.25f;
        [Unit("m/s")][SerializeField, Min(0f)] private float throwUp = 7f;
        [Unit("m/s")][SerializeField, Min(0f)] private float throwOut = 6f;

        [Header("Character")]
        [Tooltip("What one hand can comfortably hold against. Higher = needs fewer hands on the truck, and is harder to shake.")]
        [Unit("m/s²")][SerializeField, Min(0.1f)] private float handStrength = 4f;
        [Tooltip("Extra hands it keeps on the truck when it isn't in a hurry.")]
        [SerializeField, Range(0, 5)] private int caution = 2;
        [Tooltip("After being thrown off, it keeps this many extra hands on, however urgent it is: one more per fall, up to this.")]
        [SerializeField, Range(0, 3)] private int mostLessons = 2;
        [Tooltip("How often it reconsiders. Slower = easier to surprise.")]
        [Unit("s")][SerializeField, Min(0.05f)] private float reactionTime = 0.3f;
        [Tooltip("How quickly a rough ride is forgotten. Lower = stays clinging for longer after a swerve.")]
        [Unit("m/s²/s")][SerializeField, Min(0f)] private float nerve = 6f;
        [Tooltip("How long one hand takes to pull one strap off.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float pullTime = 7f;

        [Header("Urgency (0 = patient, 1 = keeps no hands spare)")]
        [SerializeField, Range(0f, 1f)] private float urgency;
        [Tooltip("How fast it grows. Twice this while the truck is getting away.")]
        [SerializeField, Min(0f)] private float urgencyPerSecond = 0.02f;
        [SerializeField, Min(0f)] private float urgencyPerFall = 0.25f;

        [Header("Readout (changing these does nothing)")]
        [SerializeField] private ClaimantState state;
        [SerializeField] private float load, steadyFor, speed, distance;
        [SerializeField] private int holding, pulling, slipped;
        [SerializeField] private bool fallingBack;
        [SerializeField] private string after;
        [SerializeField] private float mostAnnoyed;
        [SerializeField] private int lessons;

        private ClaimantMotor _motor;
        private ClaimantBody _body;
        private ClaimantWounds _wounds;
        private ClaimantState _before;
        private float _steadyFor;                  // s
        private float _opening;                    // where round the truck it wants to leap from (degrees, 0 = ahead)
        private float _nextOpening;                // when it looks for another one
        private float _stepDistance;               // m out from the truck
        private float _step;                       // how far round it's running for now, on its way there (degrees)
        private Vector3 _thrownFrom;               // in the truck's space
        private float _sore;                       // 1 = just thrown off, fading to 0

        private ClaimantTemper.Person _prey;        // who it's after, or null: the cargo
        private float _carriedFor;                 // s it has had the cargo
        private float _beatenFor;                  // s
        private int _lessons;                      // falls it has learned from: extra hands it keeps on
        private float _huntedFor;                  // s
        private float _grabbedFor;                 // s, times hands

        private float _felt;          // the worst load lately, fading with Nerve
        private float _nextThought;
        private float _unheld;        // s with no hand holding
        private float[] _strength;    // times Hand Strength: no two hands are the same, so they don't all slip at once
        private float[] _tired;       // 0 fresh .. 1 slips
        private float[] _jobTime;

        private int Arms => _body.ArmCount;

        private void Awake()
        {
            _motor = GetComponent<ClaimantMotor>();
            _body = GetComponent<ClaimantBody>();
            _wounds = GetComponent<ClaimantWounds>();

            _strength = new float[Arms];
            _tired = new float[Arms];
            _jobTime = new float[Arms];
            for (int i = 0; i < Arms; i++) _strength[i] = Random.Range(0.85f, 1.15f);
        }

        private void OnEnable()
        {
            if (_wounds == null)
            {
                Debug.LogError($"[ClaimantMind] {name}: no ClaimantWounds, so it won't do anything.", this);
                enabled = false;
                return;
            }
            _wounds.HurtBy += temper.Shot;
            _wounds.ArmHurt += OnArmHurt;
            _wounds.ArmLost += OnArmLost;
        }

        private void OnDisable()
        {
            if (_wounds == null) return;
            _wounds.HurtBy -= temper.Shot;
            _wounds.ArmHurt -= OnArmHurt;
            _wounds.ArmLost -= OnArmLost;
        }

        private void Update()
        {
            state = _motor.State;
            if (_wounds.IsBeaten)
            {
                Retreat(Time.deltaTime);
                return;
            }
            if (state == ClaimantState.Clinging && _before != ClaimantState.Clinging) Land();
            _before = state;

            if (_motor.HasCargo && _motor.HasDen)
            {
                Escape(Time.deltaTime);
                ShowReadout();
                return;
            }
            _carriedFor = 0f;

            Fear();
            GetUrgent(Time.deltaTime);
            temper.Tick(_motor.Here, state == ClaimantState.Clinging, Time.deltaTime);
            ChoosePrey(Time.deltaTime);
            if (state == ClaimantState.Running) AroundTheTruck(Time.deltaTime);
            else _steadyFor = _nextOpening = _stepDistance = 0f;   // back on the ground, start afresh
            if (state == ClaimantState.Charging) Charge(Time.deltaTime);
            if (state == ClaimantState.Clinging) OnTheTruck(Time.deltaTime);
            ShowReadout();
        }

        private void LateUpdate()
        {
            if (_motor.Vehicle != null) temper.Look(_motor.Vehicle, _motor.Grips.Bounds);
        }

        /// <summary>It wants it more the longer this takes, and runs faster for it.</summary>
        private void GetUrgent(float dt)
        {
            bool gettingAway = state == ClaimantState.Running && Distance > LeftBehind;
            if (!fallingBack) urgency = Mathf.Min(1f, urgency + urgencyPerSecond * (gettingAway ? 2f : 1f) * dt);

            SetSpeed(1f);
        }

        /// <summary>As fast as its urgency, its wounds and what it's carrying let it.</summary>
        private void SetSpeed(float share)
        {
            float fitness = 1f - slowedByWounds * (1f - _wounds.Fitness);
            _motor.ServerSetSpeed(Mathf.Lerp(calmSpeed, desperateSpeed, urgency) * fitness * share);
        }

        // ============================================================
        // AWAY WITH THE CARGO
        // ============================================================

        /// <summary>It has the cargo, and nothing else matters: off the truck and away, however it gets off.</summary>
        private void Escape(float dt)
        {
            _carriedFor += dt;
            fallingBack = false;
            _steadyFor = _nextOpening = _stepDistance = 0f;
            SetPrey(null);
            SetSpeed(speedWithCargo);
            KeepCarrying();

            switch (state)
            {
                case ClaimantState.Clinging:
                    if (!HoldOn(dt)) Fall();   // thrown off first: the cargo goes with it
                    else if (_carriedFor > LiftTime) _motor.ServerJumpOff();
                    break;

                case ClaimantState.Running:
                    _motor.ServerEscape();
                    break;

                case ClaimantState.Escaping when _motor.DenDistance < ArriveDistance:
                    Debug.Log($"[ClaimantMind] {name}: got away with {_motor.Cargo.name}.", this);
                    _motor.Cargo.ServerSteal();
                    _motor.ServerDespawn();
                    break;
            }
        }

        /// <summary>Two arms on the cargo while it can spare them, else one. Shoot one off and another takes over.</summary>
        private void KeepCarrying()
        {
            int wanted = _wounds.ArmsLeft >= 4 ? 2 : 1;
            int carriers = _motor.Jobs.Count(JobKind.Carry, Arms);
            for (int i = Arms - 1; i >= 0 && carriers != wanted; i--)
            {
                JobKind kind = _motor.Jobs[i].Kind;
                if (kind == JobKind.Severed || (kind == JobKind.Carry) == (carriers < wanted)) continue;
                Give(i, carriers < wanted ? ArmJob.Carry : ArmJob.Hold);
                carriers += carriers < wanted ? 1 : -1;
            }
        }

        // ============================================================
        // BEING SHOT
        // ============================================================

        /// <summary>A shot arm tires at once. Enough of it and the hand slips.</summary>
        private void OnArmHurt(int arm, float damage) => _tired[arm] += damage / slipDamage;

        private void OnArmLost(int arm) => _motor.ServerSetJob(arm, ArmJob.Severed);

        /// <summary>Terrified: let go and fall back, and stay back until the fright has worn off.</summary>
        private void Fear()
        {
            if (!fallingBack && _wounds.Fear >= 1f)
            {
                fallingBack = true;
                urgency = Mathf.Max(0f, urgency - calmedByFright);
            }
            if (_wounds.Fear <= 0f) fallingBack = false;
            if (fallingBack) LetGo();
        }

        /// <summary>Beaten: let go, run away from the truck, and be gone.</summary>
        private void Retreat(float dt)
        {
            _beatenFor += dt;
            SetPrey(null);
            if (_motor.Cargo != null) _motor.Cargo.ServerDrop();   // only if it has it
            LetGo();
            _motor.ServerStopCharging();

            // Already on its way to its den: it keeps going, without the cargo.
            bool atDen = state == ClaimantState.Escaping && _motor.DenDistance < ArriveDistance;
            if (state == ClaimantState.Running) RunRoundTo(180f, RetreatDistance);
            else if (state != ClaimantState.Escaping) return;
            if (atDen || (_beatenFor > RetreatTime && Distance > GoneDistance)) _motor.ServerDespawn();
        }

        // ============================================================
        // GOING AFTER PEOPLE
        // ============================================================

        /// <summary>Stay after whoever it's after while there's a point, or pick whoever annoys it most.</summary>
        private void ChoosePrey(float dt)
        {
            if (fallingBack || _motor.HasCargo)
            {
                SetPrey(null);
                return;
            }

            if (_prey != null && CanHunt(_prey))
            {
                if (state is ClaimantState.Clinging or ClaimantState.Charging) _huntedFor += dt;
                if (_huntedFor < giveUpAfter) return;

                // Cut its losses, and get on with it.
                _prey.Forgive();
                urgency = Mathf.Min(1f, urgency + urgencyPerGivingUp);
            }

            ClaimantTemper.Person worst = null;
            float most = 1f;
            foreach (ClaimantTemper.Person person in temper.People)
            {
                float wanted = person.Wanted(urgency);
                if (wanted < most || !CanHunt(person)) continue;
                most = wanted;
                worst = person;
            }
            SetPrey(worst);
        }

        /// <summary>On the truck, or on foot nearby. While it's on the truck itself, it won't get off for someone.</summary>
        private bool CanHunt(ClaimantTemper.Person person)
        {
            if (!person.CanBeGrabbed) return false;
            if (person.OnTruck) return true;
            return _motor.OnGround && Vector3.Distance(person.Here, _motor.Here) < HuntRange;
        }

        private void SetPrey(ClaimantTemper.Person person)
        {
            if (person == _prey) return;
            _prey = person;
            _huntedFor = _grabbedFor = 0f;
            _nextOpening = 0f;
            _motor.ServerSetPrey(person?.Who);

            // Every arm drops what it was doing. Think finds them something new.
            for (int i = 0; i < Arms; i++)
            {
                JobKind kind = _motor.Jobs[i].Kind;
                if (kind is JobKind.Pull or JobKind.Grab || (kind == JobKind.Carry && person != null)) Give(i, ArmJob.Hold);
            }
        }

        /// <summary>At someone on foot: run right up to them and grab.</summary>
        private void Charge(float dt)
        {
            if (_prey == null || _prey.OnTruck || !ClearRunTo(_prey.Here))
            {
                _motor.ServerStopCharging();
                return;
            }

            TireHands(0f, dt);   // a shot hand lets go of them here too
            if (Time.time >= _nextThought)
            {
                _nextThought = Time.time + reactionTime;
                FreeOneArm();
            }
            Grab(dt);
        }

        /// <summary>The truck isn't between it and there.</summary>
        private bool ClearRunTo(Vector3 there) =>
            Mathf.Abs(Mathf.DeltaAngle(WayRound(_motor.Here, RunDistance), WayRound(there, RunDistance))) < 60f;

        /// <summary>Hold on to them for long enough and they go flying.</summary>
        private void Grab(float dt)
        {
            if (_prey == null) return;
            int hands = 0;
            for (int i = 0; i < Arms; i++)
                if (_motor.Jobs[i].Kind == JobKind.Grab && _body.IsTouching(i)) hands++;

            _grabbedFor = hands > 0 ? _grabbedFor + hands * dt : Mathf.Max(0f, _grabbedFor - dt);
            if (hands == 0 || _grabbedFor < grabTime) return;

            // Yanked toward it, up, and on past it: off the truck, at nearly the speed the truck is going.
            CharacterRoot who = _prey.Who;
            Vector3 carried = _prey.OnTruck ? _motor.VehicleVelocity * 0.8f : Vector3.zero;
            Vector3 way = _motor.transform.position - who.transform.position;
            if (who.IsSeated && !who.Riding.ServerPullOut(out way)) return;   // out through their door, whatever side it's on
            way.y = 0f;
            Vector3 thrown = way.normalized * throwOut + Vector3.up * throwUp;
            who.Ragdoll.ServerKnockDown(carried + thrown, who.transform.position + Vector3.up * 1.1f, thrown);

            _prey.Forgive();
            _lessons = 0;   // that's one problem less
            SetPrey(null);
        }

        // ============================================================
        // AROUND THE TRUCK
        // ============================================================

        /// <summary>Run round to an opening, wait there for a steady moment, and leap at whatever is nearest.</summary>
        private void AroundTheTruck(float dt)
        {
            if (_motor.Vehicle == null) return;   // the motor reports it
            _sore *= Mathf.Exp(-dt / ForgetTime);
            if (fallingBack)
            {
                RunRoundTo(180f, FallBackDistance);
                _steadyFor = _nextOpening = 0f;
                return;
            }

            if (_prey != null && !_prey.OnTruck)
            {
                // Someone on foot: straight at them, or round the truck first.
                _steadyFor = 0f;
                if (ClearRunTo(_prey.Here)) _motor.ServerCharge();
                else RunRoundTo(WayRound(_prey.Here, RunDistance), RunDistance);
                return;
            }

            // The more urgent it is, the rougher a ride it will leap into and the less it waits. At full urgency it
            // just goes, the moment it's close enough.
            float calm = 1f - urgency;
            float tooRough = steadyLoad / Mathf.Max(calm, 0.01f);
            float patience = steadyTime * calm * (1f + wariness * Soreness(_motor.Here));

            // Rough driving uses up its nerve faster than steady driving builds it, so one bump isn't a fresh start.
            bool goodChance = RunToOpening() && _motor.CanLeap && _motor.Load < tooRough;
            _steadyFor = Mathf.Max(0f, _steadyFor + (goodChance ? dt : -4f * dt));

            if (goodChance && _steadyFor >= patience) _motor.ServerLeap();
        }

        /// <summary>Round the truck to where it wants to leap from. True once it's there.</summary>
        private bool RunToOpening()
        {
            // No luck here, so try somewhere else.
            if (Time.time >= _nextOpening && _steadyFor <= 0f)
            {
                _nextOpening = Time.time + Random.Range(8f, 14f);
                _opening = PickOpening(WayRound(_motor.Here, RunDistance));
            }
            if (_prey != null) _opening = WayRound(_prey.Here, RunDistance);   // whichever side they're on
            // In a hurry, anywhere will do. After someone, it still has to be their side.
            return RunRoundTo(_opening, RunDistance) < Mathf.Lerp(15f, _prey != null ? 60f : 180f, urgency);
        }

        /// <summary>
        /// Round the truck, a step at a time, to this way round it and this far out from it. Returns how far round
        /// it still has to go (degrees).
        /// </summary>
        private float RunRoundTo(float angle, float distance)
        {
            float now = WayRound(_motor.Here, distance);
            float left = Mathf.DeltaAngle(now, angle);
            float stepLeft = Mathf.Abs(Mathf.DeltaAngle(now, _step));

            // Take the next step when it's nearly there, when it should be at another distance, or when the truck
            // has turned under it.
            if (stepLeft < 20f || stepLeft > 90f || distance != _stepDistance)
            {
                _step = now + Mathf.Clamp(left, -StepAngle, StepAngle);
                _stepDistance = distance;
                _motor.ServerSetPlace(RoamSpot(_step, distance));
            }
            return Mathf.Abs(left);
        }

        /// <summary>Which way round the truck this is (degrees, 0 = ahead), going round this far out from it.</summary>
        private float WayRound(Vector3 here, float distance)
        {
            here -= _motor.Grips.Bounds.center;
            Vector3 size = RoamSize(distance);
            return Mathf.Atan2(here.x / size.x, here.z / size.z) * Mathf.Rad2Deg;
        }

        /// <summary>
        /// Somewhere along one of the truck's four faces: the least sore of a few random places. The more urgent it
        /// is, the less far round it will go from where it is now.
        /// </summary>
        private float PickOpening(float now)
        {
            float best = 0f, leastSore = float.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                float angle = Random.Range(0, 4) * 90f + Random.Range(-25f, 25f);
                angle = now + Mathf.DeltaAngle(now, angle) * (1f - urgency);
                float soreness = Soreness(RoamSpot(angle, RunDistance));
                if (soreness >= leastSore) continue;
                leastSore = soreness;
                best = angle;
            }
            return best;
        }

        /// <summary>It runs on an oval this far out from the truck, whatever size the truck is.</summary>
        private Vector3 RoamSize(float distance) => _motor.Grips.Bounds.extents + Vector3.one * distance;

        private Vector3 RoamSpot(float angle, float distance)
        {
            Vector3 middle = _motor.Grips.Bounds.center, size = RoamSize(distance);
            float radians = angle * Mathf.Deg2Rad;
            return new Vector3(middle.x + Mathf.Sin(radians) * size.x, 0f, middle.z + Mathf.Cos(radians) * size.z);
        }

        /// <summary>How bad a memory it has of this part of the truck, 0 to 1.</summary>
        private float Soreness(Vector3 spot)
        {
            Vector3 away = spot - _thrownFrom;
            away.y = 0f;
            return _sore * Mathf.Clamp01(1f - away.magnitude / SoreSize);
        }

        // ============================================================
        // ON THE TRUCK
        // ============================================================

        private void Land()
        {
            _felt = _unheld = 0f;
            _huntedFor = 0f;   // a fresh try
            _nextThought = Time.time + reactionTime;
            for (int i = 0; i < Arms; i++) _tired[i] = _jobTime[i] = 0f;
            ClimbToWork();
        }

        /// <summary>
        /// The nearest open place around what it's after. The more hands it has at work, the further up and over it
        /// that is.
        /// </summary>
        private void ClimbToWork()
        {
            CargoLoad cargo = _motor.Cargo;
            if (_prey == null && (cargo == null || cargo.State != CargoState.Strapped)) return;   // stay where it is

            if (_prey != null && _prey.InCab)
            {
                // Someone in the cab: outside their door, level with the window.
                _motor.ServerSetPlace(_motor.OnVehicle(new Vector3(_prey.Door.x, WindowHeight, _prey.Door.z)));
                return;
            }

            int atWork = _motor.Jobs.Count(JobKind.Pull, Arms) + _motor.Jobs.Count(JobKind.Carry, Arms)
                       + _motor.Jobs.Count(JobKind.Grab, Arms);
            float drawn = atWork / (Arms - 1f);
            float rise = Mathf.Lerp(0.3f, 0.9f, drawn);
            float distance = Mathf.Lerp(1.8f, 1.5f, drawn);
            Vector3 middle = Target;

            Vector3 best = Vector3.zero;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < WorkDirections; i++)
            {
                float angle = i * 2f * Mathf.PI / WorkDirections;
                Vector3 wanted = middle + new Vector3(Mathf.Sin(angle), rise, Mathf.Cos(angle)).normalized * distance;
                Vector3 fits = _motor.OnVehicle(wanted);
                if (Vector3.Distance(fits, wanted) > 0.5f) continue;   // the truck is in the way, like the cab

                float away = Vector3.Distance(fits, _motor.Here);
                if (away >= bestDistance) continue;
                bestDistance = away;
                best = fits;
            }
            if (bestDistance < float.MaxValue) _motor.ServerSetPlace(best);
        }

        private void OnTheTruck(float dt)
        {
            _felt = Mathf.Max(_motor.Load, _felt - nerve * (1f + urgency) * dt);

            if (!HoldOn(dt))
            {
                Fall();
                return;
            }
            Work(dt);
            Grab(dt);

            if (Time.time < _nextThought) return;
            _nextThought = Time.time + reactionTime;
            Think();
        }

        /// <summary>The hands that are really gripping share the load. False if nothing is holding any more.</summary>
        private bool HoldOn(float dt)
        {
            int gripping = 0;
            for (int i = 0; i < Arms; i++)
                if (Grips(i)) gripping++;

            _unheld = gripping == 0 ? _unheld + dt : 0f;
            if (_motor.StateTime > LandingTime && _unheld > FallDelay) return false;

            TireHands(_motor.Load / Mathf.Max(1, gripping), dt);
            return true;
        }

        /// <summary>Each hand tires with what it holds and recovers when it doesn't. Too tired, or shot, and it slips.</summary>
        private void TireHands(float share, float dt)
        {
            for (int i = 0; i < Arms; i++)
            {
                _jobTime[i] += dt;
                if (_motor.Jobs[i].Kind == JobKind.Severed) continue;
                if (_motor.Jobs[i].Kind == JobKind.Slipped)
                {
                    if (_jobTime[i] > SlipTime) Give(i, ArmJob.Hold);
                    continue;
                }

                if (_motor.HasCargo && _motor.Jobs[i].Kind == JobKind.Carry) continue;   // it won't let go of that

                // Effort squared: twice the load tires a hand four times as fast.
                float effort = Grips(i) ? share / (handStrength * _strength[i]) : 0f;
                _tired[i] = Mathf.Clamp01(_tired[i] + (effort * effort - Recovery) * dt);
                if (_tired[i] < 1f) continue;
                _tired[i] = TiredAfterSlip;
                Give(i, ArmJob.Slipped);
            }
        }

        /// <summary>Working hands only get anything done while they're touching what they work on.</summary>
        private void Work(float dt)
        {
            CargoLoad cargo = _motor.Cargo;
            if (cargo == null) return;   // the motor reports it

            for (int i = 0; i < Arms; i++)
            {
                ArmJob job = _motor.Jobs[i];
                if (job.Kind == JobKind.Pull)
                {
                    if (!cargo.IsFastened(job.Strap)) Give(i, TryFindWork(i, out ArmJob next, out _) ? next : ArmJob.Hold);
                    else if (_body.IsTouching(i)) cargo.ServerLoosen(job.Strap, dt / pullTime);
                }
                else if (job.Kind == JobKind.Carry && _body.IsTouching(i) && cargo.State == CargoState.Strapped)
                {
                    cargo.ServerTake();
                }
            }
        }

        /// <summary>How many hands to hold on with, then move one arm (or, in a fright, several).</summary>
        private void Think()
        {
            bool hasCargo = _motor.IsCarrying;
            int needed = Mathf.Max(1, Mathf.CeilToInt(_felt / handStrength));
            int spare = Mathf.RoundToInt(caution * (1f - urgency)) + _lessons;
            spare = Mathf.Clamp(spare, 0, Mathf.Max(0, _wounds.ArmsLeft - needed - 1));   // never so careful that no hand is free to work
            int wanted = Mathf.Min(needed + spare, hasCargo ? _wounds.ArmsLeft - 1 : _wounds.ArmsLeft);   // never lets go of the cargo to hold on

            int holds = _motor.Jobs.Count(JobKind.Hold, Arms);
            int carriers = _motor.Jobs.Count(JobKind.Carry, Arms);

            for (int i = Arms - 1; i >= 0 && holds < wanted; i--)
            {
                JobKind kind = _motor.Jobs[i].Kind;
                if (kind != JobKind.Pull && kind != JobKind.Grab && !(kind == JobKind.Carry && carriers > 1)) continue;
                if (kind == JobKind.Carry) carriers--;
                Give(i, ArmJob.Hold);
                holds++;
            }
            // Still climbing: every hand is for that. Except for people, who get pointed at on the way.
            if (holds > wanted && (_motor.HasArrived || _prey != null)) FreeOneArm();
            ClimbToWork();
        }

        /// <summary>Put the holding arm that's best placed for it to work.</summary>
        private void FreeOneArm()
        {
            int best = -1;
            ArmJob bestJob = ArmJob.Hold;
            float bestCost = float.MaxValue;
            for (int i = 0; i < Arms; i++)
            {
                if (_motor.Jobs[i].Kind != JobKind.Hold || _jobTime[i] < Commitment) continue;
                if (!TryFindWork(i, out ArmJob job, out float cost) || cost >= bestCost) continue;
                best = i;
                bestJob = job;
                bestCost = cost;
            }
            if (best >= 0) Give(best, bestJob);
        }

        /// <summary>
        /// The person it's after, if there is one. If not, the nearest strap this arm can reach, preferring ones with
        /// fewer hands on them. With none left, the cargo.
        /// </summary>
        private bool TryFindWork(int arm, out ArmJob job, out float cost)
        {
            job = ArmJob.Hold;
            cost = float.MaxValue;
            if (_prey != null)
            {
                if (_motor.Jobs.Count(JobKind.Grab, Arms) >= GrabbingArms) return false;
                cost = Vector3.Distance(_body.Arm(arm).Root, _prey.Who.transform.position) - _body.Arm(arm).Length;
                job = ArmJob.Grab;
                return true;
            }

            CargoLoad cargo = _motor.Cargo;
            if (cargo == null || cargo.State == CargoState.Loose) return false;

            Vector3 from = _body.Arm(arm).Root;
            float reach = _body.Arm(arm).Length;

            if (cargo.State == CargoState.Held || !cargo.AnyFastened)
            {
                if (_motor.Jobs.Count(JobKind.Carry, Arms) >= 2) return false;
                cost = Vector3.Distance(from, cargo.PointOn(Vector3.zero));
                job = ArmJob.Carry;
                return cost < reach;
            }

            for (int s = 0; s < cargo.StrapCount; s++)
            {
                if (!cargo.IsFastened(s)) continue;
                float distance = Vector3.Distance(from, cargo.StrapPoint(s, from));
                if (distance > reach) continue;

                float crowding = 0f;
                for (int i = 0; i < Arms; i++)
                    if (i != arm && _motor.Jobs[i].Kind == JobKind.Pull && _motor.Jobs[i].Strap == s) crowding += 0.6f;
                if (distance + crowding >= cost) continue;
                cost = distance + crowding;
                job = ArmJob.Pull(s);
            }
            return job.Kind == JobKind.Pull;
        }

        /// <summary>Thrown off. It wants it all the more.</summary>
        private void Fall()
        {
            urgency = Mathf.Min(1f, urgency + urgencyPerFall);
            temper.ThrownOff();
            _lessons = Mathf.Min(mostLessons, _lessons + 1);
            LetGo();
        }

        /// <summary>Off the truck. If it has the cargo, that goes with it. Does nothing if it isn't on the truck.</summary>
        private void LetGo()
        {
            if (_motor.State != ClaimantState.Clinging) return;
            _thrownFrom = _motor.Here;
            _sore = 1f;
            _motor.ServerFall();
        }

        // ============================================================
        // HELPERS
        // ============================================================

        /// <summary>Where the thing it's after is, in the truck's space: the cargo, or someone on the truck.</summary>
        private Vector3 Target => _prey != null
            ? _prey.Here + Vector3.up * 0.3f
            : _motor.Vehicle.InverseTransformPoint(_motor.Cargo.Spot.position);

        /// <summary>How far it is from the middle of the truck (m).</summary>
        private float Distance => new Vector2(_motor.Here.x, _motor.Here.z).magnitude;

        private bool Grips(int arm) => _motor.Jobs[arm].Kind == JobKind.Hold && _body.IsTouching(arm);

        private void Give(int arm, ArmJob job)
        {
            if (_motor.Jobs[arm].Kind == JobKind.Severed) return;   // nothing to give it to
            _motor.ServerSetJob(arm, job);
            _jobTime[arm] = 0f;
        }

        private void ShowReadout()
        {
            load = _motor.Load;
            steadyFor = _steadyFor;
            speed = _motor.Speed;
            distance = Distance;
            holding = _motor.Jobs.Count(JobKind.Hold, Arms);
            pulling = _motor.Jobs.Count(JobKind.Pull, Arms);
            slipped = _motor.Jobs.Count(JobKind.Slipped, Arms);
            after = _prey != null ? _prey.Who.name : "Cargo";
            lessons = _lessons;
            mostAnnoyed = 0f;
            foreach (ClaimantTemper.Person person in temper.People)
                mostAnnoyed = Mathf.Max(mostAnnoyed, person.Wanted(urgency));
        }
    }
}