using UnityEngine;
using Hotshot.Cargo;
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
        private const float FallBackDistance = 14f;   // m out from the truck, keeping away from it
        private const float RetreatDistance = 70f;    // m out from the truck it heads for when it's beaten...
        private const float GoneDistance = 45f;       // ...and how far it gets before it's gone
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

        [Header("Being shot")]
        [Tooltip("How much damage to one arm makes it lose its grip.")]
        [SerializeField, Min(1f)] private float slipDamage = 60f;
        [Tooltip("How much urgency it loses when it's frightened off.")]
        [SerializeField, Range(0f, 1f)] private float calmedByFright = 0.5f;

        [Header("Character")]
        [Tooltip("What one hand can comfortably hold against. Higher = needs fewer hands on the truck, and is harder to shake.")]
        [Unit("m/s²")][SerializeField, Min(0.1f)] private float handStrength = 4f;
        [Tooltip("Extra hands it keeps on the truck when it isn't in a hurry.")]
        [SerializeField, Range(0, 5)] private int caution = 2;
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
            _wounds.ArmHurt += OnArmHurt;
            _wounds.ArmLost += OnArmLost;
        }

        private void OnDisable()
        {
            if (_wounds == null) return;
            _wounds.ArmHurt -= OnArmHurt;
            _wounds.ArmLost -= OnArmLost;
        }

        private void Update()
        {
            state = _motor.State;
            if (_wounds.IsBeaten)
            {
                Retreat();
                return;
            }
            if (state == ClaimantState.Clinging && _before != ClaimantState.Clinging) Land();
            _before = state;

            Fear();
            GetUrgent(Time.deltaTime);
            if (state == ClaimantState.Running) AroundTheTruck(Time.deltaTime);
            else _steadyFor = _nextOpening = _stepDistance = 0f;   // back on the ground, start afresh
            if (state == ClaimantState.Clinging) OnTheTruck(Time.deltaTime);
            ShowReadout();
        }

        /// <summary>It wants it more the longer this takes, and runs faster for it.</summary>
        private void GetUrgent(float dt)
        {
            bool gettingAway = state == ClaimantState.Running && Distance > LeftBehind;
            if (!fallingBack) urgency = Mathf.Min(1f, urgency + urgencyPerSecond * (gettingAway ? 2f : 1f) * dt);

            float fitness = 1f - slowedByWounds * (1f - _wounds.Fitness);
            _motor.ServerSetSpeed(Mathf.Lerp(calmSpeed, desperateSpeed, urgency) * fitness);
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
        private void Retreat()
        {
            LetGo();
            if (state != ClaimantState.Running) return;
            RunRoundTo(180f, RetreatDistance);
            if (Distance > GoneDistance) _motor.ServerDespawn();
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
                _opening = PickOpening(WayRound(RunDistance));
            }
            return RunRoundTo(_opening, RunDistance) < Mathf.Lerp(15f, 180f, urgency);   // in a hurry, anywhere near will do
        }

        /// <summary>
        /// Round the truck, a step at a time, to this way round it and this far out from it. Returns how far round
        /// it still has to go (degrees).
        /// </summary>
        private float RunRoundTo(float angle, float distance)
        {
            float now = WayRound(distance);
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

        /// <summary>Which way round the truck it is now (degrees, 0 = ahead).</summary>
        private float WayRound(float distance)
        {
            Vector3 here = _motor.Here - _motor.Grips.Bounds.center;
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
            _nextThought = Time.time + reactionTime;
            for (int i = 0; i < Arms; i++) _tired[i] = _jobTime[i] = 0f;
            ClimbToWork();
        }

        /// <summary>
        /// The nearest open place around the cargo. The more hands it has at work, the further up and over the
        /// cargo that is.
        /// </summary>
        private void ClimbToWork()
        {
            CargoLoad cargo = _motor.Cargo;
            if (cargo == null || cargo.State != CargoState.Strapped) return;   // stay where it is

            float drawn = (_motor.Jobs.Count(JobKind.Pull, Arms) + _motor.Jobs.Count(JobKind.Carry, Arms)) / (Arms - 1f);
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

            float share = _motor.Load / Mathf.Max(1, gripping);
            for (int i = 0; i < Arms; i++)
            {
                _jobTime[i] += dt;
                if (_motor.Jobs[i].Kind == JobKind.Severed) continue;
                if (_motor.Jobs[i].Kind == JobKind.Slipped)
                {
                    if (_jobTime[i] > SlipTime) Give(i, ArmJob.Hold);
                    continue;
                }

                // Effort squared: twice the load tires a hand four times as fast.
                float effort = Grips(i) ? share / (handStrength * _strength[i]) : 0f;
                _tired[i] = Mathf.Clamp01(_tired[i] + (effort * effort - Recovery) * dt);
                if (_tired[i] < 1f) continue;
                _tired[i] = TiredAfterSlip;
                Give(i, ArmJob.Slipped);
            }
            return true;
        }

        /// <summary>Working hands only get anything done while they're touching what they work on.</summary>
        private void Work(float dt)
        {
            CargoLoad cargo = _motor.Cargo;
            if (cargo == null) return;   // the motor reports it
            if (_motor.Jobs.Count(JobKind.Carry, Arms) == 0) cargo.ServerDrop();   // the arms that had it were shot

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
            int spare = Mathf.RoundToInt(caution * (1f - urgency));
            int wanted = Mathf.Min(needed + spare, hasCargo ? _wounds.ArmsLeft - 1 : _wounds.ArmsLeft);   // never lets go of the cargo to hold on

            int holds = _motor.Jobs.Count(JobKind.Hold, Arms);
            int carriers = _motor.Jobs.Count(JobKind.Carry, Arms);

            for (int i = Arms - 1; i >= 0 && holds < wanted; i--)
            {
                JobKind kind = _motor.Jobs[i].Kind;
                if (kind != JobKind.Pull && !(kind == JobKind.Carry && carriers > 1)) continue;
                if (kind == JobKind.Carry) carriers--;
                Give(i, ArmJob.Hold);
                holds++;
            }
            if (holds > wanted && _motor.HasArrived) FreeOneArm();   // still climbing: every hand is for that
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

        /// <summary>The nearest strap this arm can reach, preferring ones with fewer hands on them. With none left, the cargo.</summary>
        private bool TryFindWork(int arm, out ArmJob job, out float cost)
        {
            job = ArmJob.Hold;
            cost = float.MaxValue;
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
            LetGo();
        }

        /// <summary>Off the truck, without the cargo. Does nothing if it isn't on it.</summary>
        private void LetGo()
        {
            if (_motor.State != ClaimantState.Clinging) return;
            if (_motor.Cargo != null) _motor.Cargo.ServerDrop();   // only if it's holding it
            _thrownFrom = _motor.Here;
            _sore = 1f;
            _motor.ServerFall();
        }

        // ============================================================
        // HELPERS
        // ============================================================

        /// <summary>Where the thing it's after is, in the truck's space. Always the cargo, until it can want a person.</summary>
        private Vector3 Target => _motor.Vehicle.InverseTransformPoint(_motor.Cargo.Spot.position);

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
        }
    }
}