using UnityEngine;
using Hotshot.Cargo;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Decides what the claimant does: when to leap, and what each arm is for. ClaimantMotor and ClaimantBody do it.
    ///
    /// Beside the truck it drifts along looking for its chance: it leaps from wherever it is, once the ride
    /// has been steady for long enough, and it avoids the side it was last thrown from. Then it climbs to the cargo.
    ///
    /// On the truck there's one rule. It keeps as many hands holding on as it thinks it needs, plus a few spare,
    /// and puts the rest to work. Feeling the truck throw it about makes it want more hands on; urgency makes it
    /// keep fewer spare. Hands that hold too much for too long tire and slip. Careful, desperate, clutching and
    /// shaken off are all just what that looks like from outside.
    ///
    /// Leave it unticked: the motor switches it on, on the server only.
    /// </summary>
    [RequireComponent(typeof(ClaimantMotor), typeof(ClaimantBody))]
    public sealed class ClaimantMind : MonoBehaviour
    {
        private const float Commitment = 0.5f;     // s an arm sticks with a job, unless it's needed to hold on
        private const float SlipTime = 0.6f;       // s a slipped hand flails before it can grab again
        private const float FallDelay = 0.2f;      // s with nothing holding before it falls
        private const float LandingTime = 0.5f;    // s after landing before it can fall
        private const float Recovery = 0.15f;      // how fast a rested hand recovers (per second)
        private const float BesideDistance = 3.1f; // m out from the middle of the truck, running beside it
        private const float BehindDistance = 6f;   // m behind it, when crossing to the other side
        private const float LandingHeight = 1.7f;  // m up the truck's side
        private const float ForgetTime = 60f;      // s for a grudge against a side to fade to about a third
        private const float SideHabit = 1.5f;      // m closer the other side has to be before it changes its mind
        private const float TiredAfterSlip = 0.5f; // a hand that slipped is already half tired when it grabs again

        [Header("Picking its moment")]
        [Tooltip("It waits for the truck to be steady for this long before it leaps. Urgency cuts this short.")]
        [Unit("s")][SerializeField, Min(0f)] private float steadyTime = 3f;
        [Tooltip("What counts as steady: a load below this.")]
        [Unit("m/s²")][SerializeField, Min(0f)] private float steadyLoad = 4f;
        [Tooltip("Only leaps while running faster than this.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float leapAboveSpeed = 5f;
        [Tooltip("How much it avoids a side of the truck it fell from, as metres of extra distance per fall.")]
        [Unit("m")][SerializeField, Min(0f)] private float grudge = 10f;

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
        [SerializeField, Min(0f)] private float urgencyPerSecond = 0.02f;
        [SerializeField, Min(0f)] private float urgencyPerFall = 0.25f;

        [Header("Readout (changing these does nothing)")]
        [SerializeField] private ClaimantState state;
        [SerializeField] private float load, steadyFor;
        [SerializeField] private int holding, pulling, slipped;

        private ClaimantMotor _motor;
        private ClaimantBody _body;
        private ClaimantState _before;
        private float _steadyFor;                  // s
        private float _side = 1f;                  // the side it wants: 1 = right, -1 = left
        private float _leftGrudge, _rightGrudge;   // m
        private float _along, _nextDrift;          // how far along the truck it's drifting to, and when it picks again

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

            _strength = new float[Arms];
            _tired = new float[Arms];
            _jobTime = new float[Arms];
            for (int i = 0; i < Arms; i++) _strength[i] = Random.Range(0.85f, 1.15f);
        }

        private void Update()
        {
            state = _motor.State;
            if (state == ClaimantState.Clinging && _before != ClaimantState.Clinging) Land();
            _before = state;

            if (state == ClaimantState.Running) BesideTheTruck(Time.deltaTime);
            else _steadyFor = 0f;
            if (state == ClaimantState.Clinging) OnTheTruck(Time.deltaTime);
            ShowReadout();
        }

        // ============================================================
        // BESIDE THE TRUCK
        // ============================================================

        /// <summary>Drift up and down alongside, and leap from wherever it is when the moment is right.</summary>
        private void BesideTheTruck(float dt)
        {
            if (_motor.Vehicle == null) return;   // the motor reports it
            Vector3 here = _motor.Here;

            // Rough driving uses up its nerve faster than steady driving builds it, so one bump isn't a fresh start.
            _steadyFor = Mathf.Max(0f, _steadyFor + (_motor.Load < steadyLoad ? dt : -4f * dt));
            PickSide(here, dt);

            if (here.x * _side < 1.5f)
            {
                // It can't run through the truck: drop back, cross behind it, then come up the other side.
                float x = here.z > -BehindDistance + 1f ? Mathf.Sign(here.x) : _side;
                _motor.ServerSetPlace(new Vector3(x * BesideDistance, 0f, -BehindDistance));
                return;
            }

            if (Time.time >= _nextDrift)
            {
                _nextDrift = Time.time + Random.Range(1f, 3f);
                _along = Random.Range(-2.4f, 1.4f);
            }
            _motor.ServerSetPlace(new Vector3(_side * BesideDistance, 0f, _along));

            float patience = Mathf.Lerp(steadyTime, steadyTime * 0.2f, urgency);
            if (_steadyFor < patience || _motor.Velocity.magnitude < leapAboveSpeed) return;

            // Straight at the truck from here. Refused if it's still too far off, and tried again next frame.
            _motor.ServerTryLeap(new Vector3(_side * 1.6f, LandingHeight, Mathf.Clamp(here.z, -2.1f, 1.4f)));
        }

        /// <summary>The nearer side, counting one it was thrown from as further away until it forgets.</summary>
        private void PickSide(Vector3 here, float dt)
        {
            float fade = Mathf.Exp(-dt / ForgetTime);
            _leftGrudge *= fade;
            _rightGrudge *= fade;

            float left = Mathf.Abs(here.x + BesideDistance) + _leftGrudge;
            float right = Mathf.Abs(here.x - BesideDistance) + _rightGrudge;
            float other = _side > 0f ? left : right, mine = _side > 0f ? right : left;
            if (other < mine - SideHabit) _side = -_side;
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
        /// Beside the cargo, on the side it's already on. The more hands it has at work, the further up and over
        /// the cargo it goes.
        /// </summary>
        private void ClimbToWork()
        {
            CargoLoad cargo = _motor.Cargo;
            if (cargo == null || cargo.State != CargoState.Strapped) return;   // stay where it is

            float drawn = (_motor.Jobs.Count(JobKind.Pull, Arms) + _motor.Jobs.Count(JobKind.Carry, Arms)) / (Arms - 1f);
            Vector3 away = new Vector3(_motor.Side, Mathf.Lerp(0.3f, 0.9f, drawn), 0f).normalized * Mathf.Lerp(1.8f, 1.5f, drawn);
            Vector3 middle = _motor.Vehicle.InverseTransformPoint(cargo.Spot.position);
            _motor.ServerSetPlace(middle + away);
        }

        private void OnTheTruck(float dt)
        {
            urgency = Mathf.Min(1f, urgency + urgencyPerSecond * dt);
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
            int wanted = Mathf.Min(needed + spare, hasCargo ? Arms - 1 : Arms);   // never lets go of the cargo to hold on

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
            if (holds > wanted) FreeOneArm();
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

        private void Fall()
        {
            if (_motor.IsCarrying) _motor.Cargo.ServerDrop();
            urgency = Mathf.Min(1f, urgency + urgencyPerFall);
            if (_motor.Side > 0f) _rightGrudge += grudge;
            else _leftGrudge += grudge;
            _motor.ServerFall();
        }

        // ============================================================
        // HELPERS
        // ============================================================

        private bool Grips(int arm) => _motor.Jobs[arm].Kind == JobKind.Hold && _body.IsTouching(arm);

        private void Give(int arm, ArmJob job)
        {
            _motor.ServerSetJob(arm, job);
            _jobTime[arm] = 0f;
        }

        private void ShowReadout()
        {
            load = _motor.Load;
            steadyFor = _steadyFor;
            holding = _motor.Jobs.Count(JobKind.Hold, Arms);
            pulling = _motor.Jobs.Count(JobKind.Pull, Arms);
            slipped = _motor.Jobs.Count(JobKind.Slipped, Arms);
        }
    }
}