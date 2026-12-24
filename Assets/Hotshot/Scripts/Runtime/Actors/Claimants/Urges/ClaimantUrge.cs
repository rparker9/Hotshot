namespace Hotshot.Claimants
{
    /// <summary>
    /// Something it could want. Each urge answers two questions on its own, without knowing about the others: how much
    /// do I want this right now, and what does that make my body and tentacles do?
    ///
    /// The strongest one gets its way (ClaimantMind). To teach it something new, write another of these and add it to
    /// the list there. Nothing else has to change.
    /// </summary>
    public abstract class ClaimantUrge
    {
        /// <summary>
        /// How much each urge wants, against the others: every urge's weights in one place, so the balance between them
        /// can be read (and changed) here. Wants run from 0 (not at all) up; the strongest wins.
        ///   Stalk  Idle                                           nothing better to do
        ///   Feed   FoodLeast + FoodFromHunger × hunger            0.3 full .. 0.7 starving
        ///   Fight  Grudge × grudge × (0.5 + aggression) × (1 − 0.6 × fear), never above MostGrudge
        ///   Flee   Panic + how far its fear is past its line      always beats the rest
        /// </summary>
        public static class Weights
        {
            public const float Idle = 0.05f;
            public const float FoodLeast = 0.3f, FoodFromHunger = 0.4f;
            public const float Grudge = 0.8f, MostGrudge = 0.95f;
            public const float Panic = 1f;
            /// <summary>How much more it wants what it's already doing, so it doesn't dither (ClaimantMind).</summary>
            public const float Stubbornness = 0.1f;
        }

        protected readonly ClaimantMind Me;

        protected ClaimantUrge(ClaimantMind me) => Me = me;

        /// <summary>How much it wants this right now: 0 = not at all, about 1 = badly.</summary>
        public abstract float Want();

        /// <summary>Every frame while this is what it wants most: say where to be (Motor.ServerGo), and do the work.</summary>
        public abstract void Act(float dt);

        /// <summary>This has just become what it wants most.</summary>
        public virtual void Begin() { }
        /// <summary>Something else matters more now.</summary>
        public virtual void End() { }
        /// <summary>It has just got aboard, while wanting this.</summary>
        public virtual void Landed() { }

        /// <summary>Something for this tentacle to do about it. The tentacle with the lowest cost gets the job.</summary>
        public virtual bool TryFindWork(int tentacle, out TentacleJob job, out float cost)
        {
            job = TentacleJob.Hold;
            cost = 0f;
            return false;
        }

        /// <summary>Its tentacles start on this before it has climbed all the way there.</summary>
        public virtual bool WorksOnTheWay => false;
    }
}
