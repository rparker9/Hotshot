using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// What each arm is for. One rule: keep as many hands holding on as it thinks it needs, plus a few spare, and put the
    /// rest to work on whatever it wants most (ClaimantUrge.TryFindWork). Feeling the truck throw it about makes it
    /// want more hands on; hunger makes it keep fewer spare; being thrown off teaches it to keep more. Hands that hold
    /// too much for too long tire and slip; the ride can also tear a hand off outright (ClaimantHolds, Torn).
    /// Server only, like the mind.
    /// </summary>
    public sealed class ClaimantHands
    {
        private const float Commitment = 0.5f;     // s an arm sticks with a job, unless it's needed to hold on
        private const float SlipTime = 0.6f;       // s a slipped hand flails before it can grab again
        private const float FallDelay = 0.2f;      // s with nothing holding before it falls
        private const float LandingTime = 0.5f;    // s after landing before it can fall
        private const float Recovery = 0.15f;      // how fast a rested hand recovers (per second)
        private const float TiredAfterSlip = 0.5f; // a hand that slipped is already half tired when it grabs again

        private readonly ClaimantMind _me;
        private readonly float[] _strength;   // times Hand Strength: no two are the same, so they don't all slip at once
        private readonly float[] _tired;      // 0 fresh .. 1 slips
        private readonly float[] _jobTime;    // s
        private float _felt;                  // the worst load lately, fading with Nerve
        private float _unheld;                // s with no hand holding

        public ClaimantHands(ClaimantMind me)
        {
            _me = me;
            _strength = new float[Arms];
            _tired = new float[Arms];
            _jobTime = new float[Arms];
            for (int i = 0; i < Arms; i++) _strength[i] = Random.Range(0.85f, 1.15f);
        }

        public int Arms => _me.Body.ArmCount;
        public int Count(JobKind kind) => _me.Motor.Jobs.Count(kind, Arms);
        /// <summary>0 = fresh, 1 = about to slip.</summary>
        public float Tired(int arm) => _tired[arm];
        /// <summary>Falls it has learned from: extra hands it keeps on.</summary>
        public int Lessons { get; private set; }

        // ============================================================
        // THINGS THAT HAPPEN TO IT
        // ============================================================

        public void Landed()
        {
            _felt = _unheld = 0f;
            for (int i = 0; i < Arms; i++) _tired[i] = _jobTime[i] = 0f;
        }

        /// <summary>A shot arm tires at once. Enough of it and the hand slips.</summary>
        public void Hurt(int arm, float damage) => _tired[arm] += damage / _me.Profile.toughness.slipDamage;

        public void Lost(int arm) => _me.Motor.ServerSetJob(arm, ArmJob.Severed);

        /// <summary>The ride tore this hand off its hold (ClaimantHolds): it flails, then grabs again, already tired.</summary>
        public void Torn(int arm)
        {
            if (_me.Motor.Jobs[arm].Kind != JobKind.Hold) return;
            _tired[arm] = Mathf.Max(_tired[arm], TiredAfterSlip);
            Give(arm, ArmJob.Slipped);
        }

        public void LearnFromFall() => Lessons = Mathf.Min(_me.Profile.grip.mostLessons, Lessons + 1);

        public void ForgetLessons() => Lessons = 0;

        // ============================================================
        // HOLDING ON
        // ============================================================

        /// <summary>Every frame: hands tire, slip and recover. False if it's on the truck and nothing is holding any more.</summary>
        public bool HoldOn(float dt)
        {
            if (!_me.Motor.IsHolding)
            {
                Tire(0f, dt);
                return true;
            }

            _felt = Mathf.Max(_me.Motor.Load, _felt - _me.Profile.grip.nerve * (1f + _me.Feelings.Hunger) * dt);

            int gripping = 0;
            for (int i = 0; i < Arms; i++)
                if (Grips(i)) gripping++;
            _unheld = gripping == 0 ? _unheld + dt : 0f;
            if (_me.Motor.SituationTime > LandingTime && _unheld > FallDelay) return false;

            Tire(_me.Motor.Load / Mathf.Max(1, gripping), dt);
            return true;
        }

        private bool Grips(int arm) => _me.Motor.Jobs[arm].Kind == JobKind.Hold && _me.Body.IsTouching(arm);

        private void Tire(float share, float dt)
        {
            for (int i = 0; i < Arms; i++)
            {
                _jobTime[i] += dt;
                JobKind kind = _me.Motor.Jobs[i].Kind;
                if (kind == JobKind.Severed) continue;
                if (kind == JobKind.Slipped)
                {
                    if (_jobTime[i] > SlipTime) Give(i, ArmJob.Hold);
                    continue;
                }
                if (kind == JobKind.Carry && _me.Motor.HasCargo) continue;   // it won't let go of that

                // Effort squared: twice the load tires a hand four times as fast.
                float effort = _me.Motor.IsHolding && Grips(i) ? share / (_me.Profile.grip.handStrength * _strength[i]) : 0f;
                _tired[i] = Mathf.Clamp01(_tired[i] + (effort * effort - Recovery) * dt);
                if (_tired[i] < 1f) continue;
                _tired[i] = TiredAfterSlip;
                Give(i, ArmJob.Slipped);
            }
        }

        // ============================================================
        // PUTTING THEM TO WORK
        // ============================================================

        /// <summary>Each time it thinks: how many hands to hold on with, then move one arm (or, in a fright, several).</summary>
        public void Think(ClaimantUrge urge)
        {
            if (!_me.Motor.IsHolding)
            {
                FreeOneArm(urge);
                return;
            }

            int left = _me.Wounds.ArmsLeft;
            int needed = Mathf.Max(1, Mathf.CeilToInt(_felt / _me.Profile.grip.handStrength));
            int spare = Mathf.RoundToInt(_me.Profile.grip.caution * (1f - _me.Feelings.Hunger)) + Lessons;
            spare = Mathf.Clamp(spare, 0, Mathf.Max(0, left - needed - 1));   // never so careful that no hand is free to work
            int wanted = Mathf.Min(needed + spare, left);

            int holds = Count(JobKind.Hold);
            for (int i = Arms - 1; i >= 0 && holds < wanted; i--)
            {
                if (!IsWorking(i)) continue;
                Give(i, ArmJob.Hold);
                holds++;
            }
            // Still climbing: every hand is for that, unless what it wants can start on the way.
            if (holds > wanted && (_me.Motor.HasArrived || urge.WorksOnTheWay)) FreeOneArm(urge);
        }

        /// <summary>Busy with something it could be called away from. The cargo, once it has it, isn't.</summary>
        private bool IsWorking(int arm)
        {
            JobKind kind = _me.Motor.Jobs[arm].Kind;
            return kind is JobKind.Pull or JobKind.Grab || (kind == JobKind.Carry && !_me.Motor.HasCargo);
        }

        /// <summary>Put the holding arm that's best placed for it to work.</summary>
        private void FreeOneArm(ClaimantUrge urge)
        {
            int best = -1;
            ArmJob bestJob = ArmJob.Hold;
            float bestCost = float.MaxValue;
            for (int i = 0; i < Arms; i++)
            {
                if (_me.Motor.Jobs[i].Kind != JobKind.Hold || _jobTime[i] < Commitment) continue;
                if (!urge.TryFindWork(i, out ArmJob job, out float cost) || cost >= bestCost) continue;
                best = i;
                bestJob = job;
                bestCost = cost;
            }
            if (best >= 0) Give(best, bestJob);
        }

        /// <summary>It wants something else now: every working arm stops. Think finds them something new.</summary>
        public void DropWork()
        {
            for (int i = 0; i < Arms; i++)
                if (IsWorking(i)) Give(i, ArmJob.Hold);
        }

        /// <summary>Two arms on the cargo while it can spare them, else one. Shoot one off and another takes over.</summary>
        public void KeepCarrying()
        {
            int wanted = _me.Wounds.ArmsLeft >= 4 ? 2 : 1;
            int carriers = Count(JobKind.Carry);
            for (int i = Arms - 1; i >= 0 && carriers != wanted; i--)
            {
                JobKind kind = _me.Motor.Jobs[i].Kind;
                if (kind == JobKind.Severed || (kind == JobKind.Carry) == (carriers < wanted)) continue;
                Give(i, carriers < wanted ? ArmJob.Carry : ArmJob.Hold);
                carriers += carriers < wanted ? 1 : -1;
            }
        }

        public void Give(int arm, ArmJob job)
        {
            if (_me.Motor.Jobs[arm].Kind == JobKind.Severed) return;   // nothing to give it to
            _me.Motor.ServerSetJob(arm, job);
            _jobTime[arm] = 0f;
        }
    }
}
