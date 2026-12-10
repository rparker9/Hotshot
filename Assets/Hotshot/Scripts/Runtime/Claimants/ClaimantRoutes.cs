using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// How it gets to things: round the truck without cutting through it, up onto it from an opening when the moment is
    /// right, and along it to whatever it wants. The urges say what to get to; this says where to go for that now.
    /// Server only, like the mind.
    /// </summary>
    public sealed class ClaimantRoutes
    {
        private const float RunDistance = 2.2f;    // m out from the truck, running around it
        private const float StepAngle = 50f;       // degrees round the truck it runs at a time: further would cut the corners
        private const float ForgetTime = 60f;      // s for a bad memory to fade to about a third
        private const float SoreSize = 4f;         // m around where something bad happened that it's wary of
        private const int ClimbDirections = 8;     // how many places around what it wants it considers

        private readonly ClaimantMind _me;
        private float _step;                       // how far round it's running for now, on its way there (degrees, 0 = ahead)
        private float _stepDistance;               // m out from the truck
        private float _opening;                    // where round the truck it wants to leap from (degrees)
        private float _nextOpening;                // when it looks for another one
        private Vector3 _soreSpot;                 // in the truck's space
        private float _sore;                       // 1 = just happened, fading to 0
        private bool _looking;                     // it was looking for a way aboard last frame

        public ClaimantRoutes(ClaimantMind me) => _me = me;

        /// <summary>How long it has had a good chance to leap (s).</summary>
        public float Nerve { get; private set; }
        /// <summary>How long that has to be before it goes (s).</summary>
        public float Patience { get; private set; }

        private ClaimantMotor Motor => _me.Motor;

        /// <summary>Every frame, whatever it wants.</summary>
        public void Tick(float dt)
        {
            _sore *= Mathf.Exp(-dt / ForgetTime);
            if (!_looking) Nerve = _nextOpening = 0f;   // it starts afresh each time
            if (!Motor.OnGround) _stepDistance = 0f;
            _looking = false;
        }

        /// <summary>Something bad happened here.</summary>
        public void RememberThisSpot()
        {
            _soreSpot = Motor.Here;
            _sore = 1f;
        }

        // ============================================================
        // ROUND THE TRUCK
        // ============================================================

        /// <summary>
        /// Round the truck, a step at a time, to this way round it and this far out from it. Returns how far round
        /// it still has to go (degrees).
        /// </summary>
        public float RunRoundTo(float angle, float distance)
        {
            float now = WayRound(Motor.Here, distance);
            float left = Mathf.DeltaAngle(now, angle);
            float stepLeft = Mathf.Abs(Mathf.DeltaAngle(now, _step));

            // Take the next step when it's nearly there, when it should be at another distance, or when the truck
            // has turned under it.
            if (stepLeft < 20f || stepLeft > 90f || distance != _stepDistance)
            {
                _step = now + Mathf.Clamp(left, -StepAngle, StepAngle);
                _stepDistance = distance;
            }
            Motor.ServerGo(ClaimantGoal.Beside(Spot(_step, distance)));
            return Mathf.Abs(left);
        }

        /// <summary>Straight at its prey, here, on foot. Round the truck first if that's in the way.</summary>
        public void RunUpTo(Vector3 there)
        {
            float round = WayRound(there, RunDistance);
            if (Mathf.Abs(Mathf.DeltaAngle(WayRound(Motor.Here, RunDistance), round)) < 60f) Motor.ServerGo(ClaimantGoal.Prey);
            else RunRoundTo(round, RunDistance);
        }

        /// <summary>Which way round the truck this is (degrees, 0 = ahead), going round this far out from it.</summary>
        private float WayRound(Vector3 here, float distance)
        {
            here -= Motor.Grips.Bounds.center;
            Vector3 size = Oval(distance);
            return Mathf.Atan2(here.x / size.x, here.z / size.z) * Mathf.Rad2Deg;
        }

        /// <summary>It runs on an oval this far out from the truck, whatever size the truck is.</summary>
        private Vector3 Oval(float distance) => Motor.Grips.Bounds.extents + Vector3.one * distance;

        private Vector3 Spot(float angle, float distance)
        {
            Vector3 middle = Motor.Grips.Bounds.center, size = Oval(distance);
            float radians = angle * Mathf.Deg2Rad;
            return new Vector3(middle.x + Mathf.Sin(radians) * size.x, 0f, middle.z + Mathf.Cos(radians) * size.z);
        }

        // ============================================================
        // ABOARD
        // ============================================================

        /// <summary>
        /// Run round to an opening, wait there for a steady moment, and leap at whatever is nearest. After someone, the
        /// opening is on their side. Hunger makes it wait less, for less, and go less far out of its way.
        /// </summary>
        public void GetAboard(float dt, ClaimantTemper.Person after = null)
        {
            if (!Motor.OnGround) return;
            _looking = true;
            if (Motor.IsCrouching && Motor.CanLeap) return;   // about to leap: no second thoughts

            float hunger = _me.Feelings.Hunger, calm = 1f - hunger;
            ClaimantProfile.Temperament temperament = _me.Profile.temperament;

            if (after != null) _opening = WayRound(after.Here, RunDistance);
            else if (Time.time >= _nextOpening && Nerve <= 0f)   // no luck here, so try somewhere else
            {
                _nextOpening = Time.time + Random.Range(8f, 14f);
                _opening = PickOpening(hunger);
            }
            bool atOpening = RunRoundTo(_opening, RunDistance) < Mathf.Lerp(15f, after != null ? 60f : 180f, hunger);

            // Rough driving uses up its nerve faster than steady driving builds it, so one bump isn't a fresh start.
            float tooRough = temperament.steadyLoad / Mathf.Max(calm, 0.01f);
            bool goodChance = atOpening && Motor.CanLeap && Motor.Load < tooRough;
            Nerve = Mathf.Max(0f, Nerve + (goodChance ? dt : -4f * dt));
            Patience = temperament.steadyTime * calm * (1f + temperament.wariness * Soreness(Motor.Here));
            if (goodChance && Nerve >= Patience) Motor.ServerGo(ClaimantGoal.Aboard(Motor.Landing));
        }

        /// <summary>
        /// Somewhere along one of the truck's four faces: the least sore of a few random places. The hungrier it is, the
        /// less far round it will go from where it is now.
        /// </summary>
        private float PickOpening(float hunger)
        {
            float now = WayRound(Motor.Here, RunDistance);
            float best = 0f, leastSore = float.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                float angle = Random.Range(0, 4) * 90f + Random.Range(-25f, 25f);
                angle = now + Mathf.DeltaAngle(now, angle) * (1f - hunger);
                float soreness = Soreness(Spot(angle, RunDistance));
                if (soreness >= leastSore) continue;
                leastSore = soreness;
                best = angle;
            }
            return best;
        }

        /// <summary>How bad a memory it has of this part of the truck, 0 to 1.</summary>
        private float Soreness(Vector3 spot)
        {
            Vector3 away = spot - _soreSpot;
            away.y = 0f;
            return _sore * Mathf.Clamp01(1f - away.magnitude / SoreSize);
        }

        /// <summary>
        /// Along the truck to the nearest open place around this point (the truck's space). The more hands it has at work,
        /// the further up and over it that is.
        /// </summary>
        public void ClimbTo(Vector3 middle)
        {
            int atWork = _me.Hands.Count(JobKind.Pull) + _me.Hands.Count(JobKind.Carry) + _me.Hands.Count(JobKind.Grab);
            float drawn = atWork / (_me.Hands.Arms - 1f);
            float rise = Mathf.Lerp(0.3f, 0.9f, drawn);
            float distance = Mathf.Lerp(1.8f, 1.5f, drawn);

            Vector3 best = Motor.Here;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < ClimbDirections; i++)
            {
                float angle = i * 2f * Mathf.PI / ClimbDirections;
                Vector3 wanted = middle + new Vector3(Mathf.Sin(angle), rise, Mathf.Cos(angle)).normalized * distance;
                Vector3 fits = Motor.OnVehicle(wanted);
                if (Vector3.Distance(fits, wanted) > 0.5f) continue;   // the truck is in the way, like the cab

                float away = Vector3.Distance(fits, Motor.Here);
                if (away >= bestDistance) continue;
                bestDistance = away;
                best = fits;
            }
            Motor.ServerGo(ClaimantGoal.Aboard(best));
        }
    }
}
