using UnityEngine;
using Hotshot.Characters;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Fight: go for whoever it has a grudge against (ClaimantTemper: shot it, crowded it, threw it off), in the cab, on
    /// the bed or on foot. It gets to them, grabs them and throws them. Taking too long, it cuts its losses. How badly it
    /// wants to is the grudge, times its aggression, less its fear.
    /// </summary>
    public sealed class Fight : ClaimantUrge
    {
        private const int GrabbingTentacles = 2;
        private const float HuntRange = 20f;     // m: someone on foot further off than this isn't worth it
        private const float WindowHeight = 1.7f; // m

        private ClaimantTemper.Person _worst;    // who it's angriest with, of those it could get
        private ClaimantTemper.Person _after;    // who it's going after
        private float _tried;                    // s
        private float _grabbed;                  // s, times tentacles

        public Fight(ClaimantMind me) : base(me) { }

        /// <summary>As strong as its grudge, times its aggression. Fear makes it think twice.</summary>
        public override float Want()
        {
            _worst = null;

            float most = 0f;
            foreach (ClaimantTemper.Person person in Me.Temper.People)
            {
                if (!CanGet(person)) continue;
                float wanted = person.Wanted(Me.Feelings.Hunger) + (person == _after ? 0.2f : 0f);
                if (wanted <= most) continue;
                most = wanted;
                _worst = person;
            }
            if (_worst == null) return 0f;
            float want = Weights.Grudge * _worst.Wanted(Me.Feelings.Hunger) * (0.5f + Me.Traits.Aggression) * (1f - 0.6f * Me.Feelings.Fear);
            return Mathf.Min(Weights.MostGrudge, want);
        }

        /// <summary>On the truck, or on foot nearby. While it's on the truck itself, it won't get off for someone.</summary>
        private bool CanGet(ClaimantTemper.Person person) =>
            person.CanBeGrabbed
            && (person.OnTruck || (!Me.Motor.IsHolding && Vector3.Distance(person.Here, Me.Motor.Here) < HuntRange));

        public override void Landed() => _tried = 0f;   // a fresh try

        public override void End() => GoAfter(null);

        private void GoAfter(ClaimantTemper.Person person)
        {
            if (person == _after) return;
            _after = person;
            _tried = _grabbed = 0f;
            Me.Tentacles.DropWork();
            Me.Motor.ServerSetPrey(person?.Who);
        }

        public override void Act(float dt)
        {
            GoAfter(_worst);

            if (Me.Motor.IsHolding || Me.Motor.Goal.Kind == GoalKind.Prey) _tried += dt;
            if (_tried > Me.Profile.grudges.giveUpChasingAfter)
            {
                _after.Forgive();
                Me.Feelings.Failed();
                return;
            }

            if (Me.Motor.IsHolding) ClimbToThem();
            else if (_after.OnTruck) Me.Routes.GetAboard(_after);
            else if (Me.Motor.OnGround) Me.Routes.RunUpTo(_after.Here);
            Grab(dt);
        }

        private void ClimbToThem()
        {
            if (!Me.IsThinking) return;
            if (_after.InCab)   // outside their door, level with the window
                Me.Motor.ServerGo(ClaimantGoal.Aboard(Me.Motor.OnVehicle(new Vector3(_after.Door.x, WindowHeight, _after.Door.z))));
            else
                Me.Routes.ClimbTo(_after.Here + Vector3.up * 0.3f);
        }

        /// <summary>Hold on to them for long enough and they go flying.</summary>
        private void Grab(float dt)
        {
            int tentacles = 0;
            for (int i = 0; i < Me.Tentacles.Slots; i++)
                if (Me.Motor.Jobs[i].Kind == JobKind.Grab && Me.Body.IsTouching(i)) tentacles++;

            _grabbed = tentacles > 0 ? _grabbed + tentacles * dt : Mathf.Max(0f, _grabbed - dt);
            if (tentacles == 0 || _grabbed < Me.Profile.grudges.grabTimeToThrow) return;

            // Yanked toward it, up, and on past it: off the truck, at nearly the speed the truck is going.
            CharacterRoot who = _after.Who;
            Vector3 carried = _after.OnTruck ? Me.Motor.VehicleVelocity * 0.8f : Vector3.zero;
            Vector3 way = Me.transform.position - who.transform.position;
            if (who.IsSeated && !who.Riding.ServerPullOut(out way)) return;   // out through their door, whatever side it's on
            way.y = 0f;
            Vector3 thrown = way.normalized * Me.Profile.grudges.throwOutSpeed + Vector3.up * Me.Profile.grudges.throwUpSpeed;
            who.Ragdoll.ServerKnockDown(carried + thrown, who.transform.position + Vector3.up * 1.1f, thrown);

            _after.Forgive();
            Me.Tentacles.ForgetLessons();   // that's one problem less
        }

        public override bool TryFindWork(int tentacle, out TentacleJob job, out float cost)
        {
            job = TentacleJob.Grab;
            cost = float.MaxValue;
            if (_after == null || Me.Tentacles.Count(JobKind.Grab) >= GrabbingTentacles) return false;
            cost = Vector3.Distance(Me.Body.RootOf(tentacle), _after.Who.transform.position) - Me.Body.LengthOf(tentacle);
            return true;
        }

        /// <summary>Its tentacles point at them on the way there. That's the warning.</summary>
        public override bool WorksOnTheWay => true;
    }
}
