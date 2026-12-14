using UnityEngine;
using Hotshot.World;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Go for the best food it can sense, and eat it. Every piece gets a score, value × hunger ÷ (distance × risk) (risk:
    /// armed people near it, as this claimant judges them, worse the more scared it is), and
    /// it goes for the highest; it sticks with what it's after unless something is clearly better (Food Switch Margin), so it
    /// doesn't dither between two bodies, and once it's absorbing it doesn't switch at all.
    ///
    /// Eating: it stops at arm's length (Grab Food At Reach), and a few tentacles (Tentacles On Food) take hold of the food. Then it
    /// braces where it stands while they drag the food in (ClaimantMotor drags it, on every machine, and the claimant
    /// feels the pull back). Close enough to the knot, it absorbs it: biomass moves from the food to the claimant, hunger
    /// drops, and it slows right down. Eaten to nothing, the food is gone.
    /// </summary>
    public sealed class Feed : ClaimantUrge
    {
        private Organic _target;
        private bool _braced;     // its tentacles have hold of the food: it stays where it was when they caught it
        private Vector3 _bracedAt;

        public Feed(ClaimantMind me) : base(me) { }

        /// <summary>What it's going for, or null.</summary>
        public Organic Target => _target;
        /// <summary>How good that looks to it right now.</summary>
        public float Score { get; private set; }
        /// <summary>Absorbing it right now: slow and distracted.</summary>
        public bool IsEating { get; private set; }

        /// <summary>Tentacles go for the food as soon as it's within their reach, wherever the body has got to.</summary>
        public override bool WorksOnTheWay => true;

        public override float Want()
        {
            Choose();
            return _target == null ? 0f : 0.3f + 0.4f * Me.Feelings.Hunger;
        }

        public override void End()
        {
            IsEating = false;
            _braced = false;
            Me.Motor.ServerSetFoodSpot(null);
            Me.Motor.ServerSetMeal(null, false);
        }

        public override void Act(float dt)
        {
            // If the target has gone (eaten to nothing, or despawning), stop.
            if (_target == null || !_target.isActiveAndEnabled)   // eaten (despawning) or gone since Want
            {
                _target = null;
                End();
                return;
            }

            int holding = 0;
            for (int i = 0; i < Me.Hands.Arms; i++)
                if (Me.Motor.Jobs[i].Kind == JobKind.Eat && Me.Body.IsTouching(i)) holding++;
            Me.Motor.ServerSetMeal(_target, holding > 0);
            if (holding > 0) _target.ServerHeld(Me.Body.transform.position);   // a character goes down, and stays down
            GoTo(_target.Center, holding > 0);

            ClaimantProfile.Eating eating = Me.Profile.eating;
            float distance = Vector3.Distance(Me.Body.transform.position, _target.Center);
            float scale = Me.Body.Scale;
            IsEating = holding > 0 && distance <= Me.Body.Radius + eating.absorbReach * scale;
            if (!IsEating) return;

            float bite = _target.ServerBite(eating.absorbRate * scale * scale * dt);   // bigger mouths: × scale²
            Me.Motor.ServerAddBiomass(bite);
            Me.Feelings.Fed(bite / eating.biomassForFullMeal);
            if (_target.Biomass > 0f) return;

            // All gone: its tentacles let go of nothing, and it looks for something else.
            _target = null;
            End();
            Me.Hands.DropWork();
        }

        /// <summary>
        /// On the ground: to arm's length from it, on the side it's coming from; once its tentacles have it, it braces
        /// where it is. On the truck: climbing to it (there's no room to stand off there).
        /// </summary>
        private void GoTo(Vector3 at, bool holding)
        {
            if (Me.Motor.IsOnVehicle(at))
            {
                _braced = false;
                Me.Motor.ServerSetFoodSpot(null);
                if (Me.IsThinking) Me.Routes.ClimbTo(Me.Motor.Vehicle.InverseTransformPoint(at));
                return;
            }

            Vector3 knot = Me.Body.transform.position;
            if (holding)
            {
                if (!_braced) _bracedAt = knot;
                _braced = true;
                Me.Routes.StandAt(_bracedAt);
                return;
            }

            _braced = false;
            Vector3 away = knot - at;
            away.y = 0f;
            if (away.sqrMagnitude < 0.01f) away = Vector3.forward;
            Me.Routes.StandAt(at + away.normalized * (Me.Profile.body.tentacleLength * Me.Body.Scale * Me.Profile.eating.grabFoodAtReach));
        }

        /// <summary>A tentacle that can reach the food, while fewer than Tentacles On Food are on it. Nearest first.</summary>
        public override bool TryFindWork(int arm, out ArmJob job, out float cost)
        {
            job = ArmJob.Eat;
            cost = float.MaxValue;
            if (_target == null || Me.Hands.Count(JobKind.Eat) >= Me.Profile.eating.tentaclesOnFood) return false;
            float distance = Vector3.Distance(Me.Body.RootOf(arm), _target.Center);
            if (distance > Me.Body.LengthOf(arm)) return false;
            cost = distance;
            return true;
        }

        private void Choose()
        {
            if (IsEating && _target != null)   // busy: nothing else gets a look in
            {
                Me.Senses.Sense(_target, out float here);
                Score = ScoreOf(_target, here);
                return;
            }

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

            if (_target != null && current > 0f && bestScore < current * Me.Profile.eating.foodSwitchMargin)
            {
                Score = current;
                return;
            }
            if (best != _target)
            {
                if (Me.Current == this)   // (Want runs every frame, whatever it's doing: leave other urges' arms alone)
                {
                    Me.Motor.ServerSetFoodSpot(null);   // Act points it at the new one
                    Me.Hands.DropWork();            // tentacles on the old one let go
                }
            }
            _target = best;
            Score = bestScore;
        }

        /// <summary>value^0.7 × (0.2 + hunger) ÷ (distance cost × risk), as in the run lab.</summary>
        private float ScoreOf(Organic food, float distance)
        {
            float value = Mathf.Pow(food.Biomass, 0.7f);
            float distanceCost = 1f + distance / Me.Profile.eating.foodDistanceFalloff;
            float risk = 1f + Me.Traits.Judge(Me.Senses.Danger(food)) * (0.6f + 3f * Me.Feelings.Fear);
            return value * (0.2f + Me.Feelings.Hunger) / (distanceCost * risk);
        }
    }
}
