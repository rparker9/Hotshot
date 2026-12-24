using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// What each tentacle is for. One rule: keep as many tentacles holding on as it thinks it needs, plus a few spare, and put the
    /// rest to work on whatever it wants most (ClaimantUrge.TryFindWork). Feeling the truck throw it about makes it
    /// want more tentacles on; hunger makes it keep fewer spare; being thrown off teaches it to keep more. Tentacles that hold
    /// too much for too long tire and slip; the ride can also tear a tentacle off outright (ClaimantMass, Torn).
    /// Server only, like the mind.
    /// </summary>
    public sealed class ClaimantTentacleWork
    {
        private const float Commitment = 0.5f;     // s an tentacle sticks with a job, unless it's needed to hold on
        private const float SlipTime = 0.6f;       // s a slipped tentacle flails before it can grab again
        private const float FallDelay = 0.2f;      // s with nothing holding before it falls
        private const float LandingTime = 0.5f;    // s after landing before it can fall
        private const float Recovery = 0.15f;      // how fast a rested tentacle recovers (per second)
        private const float TiredAfterSlip = 0.5f; // a tentacle that slipped is already half tired when it grabs again

        private readonly ClaimantMind _me;
        private readonly float[] _strength;   // times Tentacle Strength: no two are the same, so they don't all slip at once
        private readonly float[] _tired;      // 0 fresh .. 1 slips
        private readonly float[] _jobTime;    // s
        private float _felt;                  // the worst load lately, fading with Nerve
        private float _unheld;                // s with no tentacle holding

        public ClaimantTentacleWork(ClaimantMind me)
        {
            _me = me;
            _strength = new float[Slots];
            _tired = new float[Slots];
            _jobTime = new float[Slots];
            for (int i = 0; i < Slots; i++) _strength[i] = Random.Range(0.85f, 1.15f);
        }

        public int Slots => _me.Body.TentacleSlots;
        public int Count(JobKind kind) => _me.Motor.Jobs.Count(kind, Slots);
        /// <summary>0 = fresh, 1 = about to slip.</summary>
        public float Tired(int tentacle) => _tired[tentacle];
        /// <summary>Falls it has learned from: extra tentacles it keeps on.</summary>
        public int Lessons { get; private set; }

        // ============================================================
        // THINGS THAT HAPPEN TO IT
        // ============================================================

        public void Landed()
        {
            _felt = _unheld = 0f;
            for (int i = 0; i < Slots; i++) _tired[i] = _jobTime[i] = 0f;
        }

        /// <summary>A shot tentacle tires at once. Enough of it and the tentacle slips.</summary>
        public void Hurt(int tentacle, float damage) => _tired[tentacle] += damage / _me.Profile.wounds.damageToLoseGrip;

        public void Lost(int tentacle) => _me.Motor.ServerSetJob(tentacle, TentacleJob.Severed);

        /// <summary>Grown back (ClaimantGrowth): a fresh tentacle, holding on.</summary>
        public void Regrow(int tentacle)
        {
            _me.Motor.ServerSetJob(tentacle, TentacleJob.Hold);
            _tired[tentacle] = _jobTime[tentacle] = 0f;
        }

        /// <summary>The ride tore this tentacle off its hold (ClaimantMass): it flails, then grabs again, already tired.</summary>
        public void Torn(int tentacle)
        {
            if (_me.Motor.Jobs[tentacle].Kind != JobKind.Hold) return;
            _tired[tentacle] = Mathf.Max(_tired[tentacle], TiredAfterSlip);
            Give(tentacle, TentacleJob.Slipped);
        }

        public void LearnFromFall() => Lessons = Mathf.Min(_me.Profile.clinging.maxExtraTentaclesFromFalls, Lessons + 1);

        public void ForgetLessons() => Lessons = 0;

        // ============================================================
        // HOLDING ON
        // ============================================================

        /// <summary>Every frame: tentacles tire, slip and recover. False if it's on the truck and nothing is holding any more.</summary>
        public bool HoldOn(float dt)
        {
            if (!_me.Motor.IsHolding)
            {
                Tire(0f, dt);
                return true;
            }

            _felt = Mathf.Max(_me.Motor.Load, _felt - _me.Profile.clinging.swerveForgetRate * (1f + _me.Feelings.Hunger) * dt);

            int gripping = 0;
            for (int i = 0; i < Slots; i++)
                if (Grips(i)) gripping++;
            _unheld = gripping == 0 ? _unheld + dt : 0f;
            if (_me.Motor.SituationTime > LandingTime && _unheld > FallDelay) return false;

            Tire(_me.Motor.Load / Mathf.Max(1, gripping), dt);
            return true;
        }

        private bool Grips(int tentacle) => _me.Motor.Jobs[tentacle].Kind == JobKind.Hold && _me.Body.IsTouching(tentacle);

        private void Tire(float share, float dt)
        {
            for (int i = 0; i < Slots; i++)
            {
                _jobTime[i] += dt;
                JobKind kind = _me.Motor.Jobs[i].Kind;
                if (kind == JobKind.Severed) continue;
                if (kind == JobKind.Slipped)
                {
                    if (_jobTime[i] > SlipTime) Give(i, TentacleJob.Hold);
                    continue;
                }

                // Effort squared: twice the load tires a tentacle four times as fast.
                float effort = _me.Motor.IsHolding && Grips(i) ? share / (_me.Profile.clinging.holdStrengthPerTentacle * _strength[i]) : 0f;
                _tired[i] = Mathf.Clamp01(_tired[i] + (effort * effort - Recovery) * dt);
                if (_tired[i] < 1f) continue;
                _tired[i] = TiredAfterSlip;
                Give(i, TentacleJob.Slipped);
            }
        }

        // ============================================================
        // PUTTING THEM TO WORK
        // ============================================================

        /// <summary>Each time it thinks: how many tentacles to hold on with, then move one tentacle (or, in a fright, several).</summary>
        public void Think(ClaimantUrge urge)
        {
            if (!_me.Motor.IsHolding)
            {
                FreeOneTentacle(urge);
                return;
            }

            int left = _me.Wounds.TentaclesLeft;
            int needed = Mathf.Max(1, Mathf.CeilToInt(_felt / _me.Profile.clinging.holdStrengthPerTentacle));
            int spare = Mathf.RoundToInt(_me.Profile.clinging.spareTentacles * (1f - _me.Feelings.Hunger)) + Lessons;
            spare = Mathf.Clamp(spare, 0, Mathf.Max(0, left - needed - 1));   // never so careful that no tentacle is free to work
            int wanted = Mathf.Min(needed + spare, left);

            int holds = Count(JobKind.Hold);
            for (int i = Slots - 1; i >= 0 && holds < wanted; i--)
            {
                if (!IsWorking(i)) continue;
                Give(i, TentacleJob.Hold);
                holds++;
            }
            // Still climbing: every tentacle is for that, unless what it wants can start on the way.
            if (holds > wanted && (_me.Motor.HasArrived || urge.WorksOnTheWay)) FreeOneTentacle(urge);
        }

        /// <summary>Busy with something it could be called away from.</summary>
        private bool IsWorking(int tentacle) => _me.Motor.Jobs[tentacle].Kind is JobKind.Grab or JobKind.Eat;

        /// <summary>Put the holding tentacle that's best placed for it to work.</summary>
        private void FreeOneTentacle(ClaimantUrge urge)
        {
            int best = -1;
            TentacleJob bestJob = TentacleJob.Hold;
            float bestCost = float.MaxValue;
            for (int i = 0; i < Slots; i++)
            {
                if (_me.Motor.Jobs[i].Kind != JobKind.Hold || _jobTime[i] < Commitment || _me.Body.IsNailed(i)) continue;
                if (!urge.TryFindWork(i, out TentacleJob job, out float cost) || cost >= bestCost) continue;
                best = i;
                bestJob = job;
                bestCost = cost;
            }
            if (best >= 0) Give(best, bestJob);
        }

        /// <summary>It wants something else now: every working tentacle stops. Think finds them something new.</summary>
        public void DropWork()
        {
            for (int i = 0; i < Slots; i++)
                if (IsWorking(i)) Give(i, TentacleJob.Hold);
        }

        public void Give(int tentacle, TentacleJob job)
        {
            if (_me.Motor.Jobs[tentacle].Kind == JobKind.Severed) return;   // nothing to give it to
            if (_me.Body.IsNailed(tentacle)) return;   // a spear holds it down
            _me.Motor.ServerSetJob(tentacle, job);
            _jobTime[tentacle] = 0f;
        }
    }
}
