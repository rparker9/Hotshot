using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Fight or flight, decided by nothing but how it feels: it flees when its fear is past what its aggression and
    /// hunger let it stand (ClaimantTraits.FleeAt; more while it's eating). Then nothing else matters: off the truck and
    /// out from it, further the more scared it is, until it has calmed down a little below that line.
    /// </summary>
    public sealed class Flee : ClaimantUrge
    {
        private const float Hysteresis = 0.1f;   // calmer than the line by this much before it stops running
        private const float LeastDistance = 10f; // m out from the truck's edge, just scared

        private bool _fleeing;

        public Flee(ClaimantMind me) : base(me) { }

        public override float Want()
        {
            bool eating = Me.Current is Feed { IsEating: true };
            float over = Me.Feelings.Fear - (Me.Traits.FleeAt(eating) - (_fleeing ? Hysteresis : 0f));
            return over > 0f ? AboveAll * 0.5f + over : 0f;   // past the line, it beats anything else it could want
        }

        public override void Begin() => _fleeing = true;
        public override void End() => _fleeing = false;

        public override void Act(float dt) =>
            Me.Routes.RunRoundTo(180f, Mathf.Lerp(LeastDistance, Me.Profile.mood.fleeDistance, Me.Feelings.Fear));
    }
}
