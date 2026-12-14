using UnityEngine;
using Hotshot.World;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Go for the best food it can sense. Every piece gets a score, value × hunger ÷ (distance × risk), and it goes for
    /// the highest; it sticks with what it's after unless something is clearly better (Switch Margin), so it doesn't
    /// dither between two bodies. Hungrier, it wants food more than anything but fear or a grudge.
    ///
    /// It doesn't eat yet: once there, it stays on it.
    /// </summary>
    public sealed class Feed : ClaimantUrge
    {
        private Organic _target;

        public Feed(ClaimantMind me) : base(me) { }

        /// <summary>What it's going for, or null.</summary>
        public Organic Target => _target;
        /// <summary>How good that looks to it right now.</summary>
        public float Score { get; private set; }

        public override float Want()
        {
            Choose();
            return _target == null ? 0f : 0.3f + 0.4f * Me.Feelings.Hunger;
        }

        public override void End() => Me.Motor.ServerSetFood(null);

        public override void Act(float dt)
        {
            if (_target == null) return;   // eaten or gone since Want: it chooses again next frame
            Vector3 at = _target.Center;
            if (Me.Motor.IsOnVehicle(at))
            {
                Me.Motor.ServerSetFood(null);
                if (Me.IsThinking) Me.Routes.ClimbTo(Me.Motor.Vehicle.InverseTransformPoint(at));
            }
            else Me.Routes.RunUpTo(_target);
        }

        private void Choose()
        {
            Organic best = null;
            float bestScore = 0f, current = 0f;
            foreach (Organic food in Organic.All)
            {
                if (!Me.Senses.Sense(food, out float distance)) continue;
                float score = ScoreOf(food, distance);
                if (food == _target) current = score;
                if (score <= bestScore) continue;
                best = food;
                bestScore = score;
            }

            if (_target != null && current > 0f && bestScore < current * Me.Profile.appetite.switchMargin)
            {
                Score = current;
                return;
            }
            if (best != _target) Me.Motor.ServerSetFood(null);   // Act points it at the new one
            _target = best;
            Score = bestScore;
        }

        /// <summary>value^0.7 × (0.2 + hunger) ÷ (distance cost × risk), as in the run lab.</summary>
        private float ScoreOf(Organic food, float distance)
        {
            float value = Mathf.Pow(food.Biomass, 0.7f);
            float distanceCost = 1f + distance / Me.Profile.appetite.distanceScale;
            float risk = 1f + Me.Senses.Danger(food) * (0.6f + 3f * Me.Feelings.Fear);
            return value * (0.2f + Me.Feelings.Hunger) / (distanceCost * risk);
        }
    }
}
