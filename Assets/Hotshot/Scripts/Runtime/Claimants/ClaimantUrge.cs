namespace Hotshot.Claimants
{
    /// <summary>
    /// Something it could want. Each urge answers two questions on its own, without knowing about the others: how much
    /// do I want this right now, and what does that make my body and hands do?
    ///
    /// The strongest one gets its way (ClaimantMind). To teach it something new, write another of these and add it to
    /// the list there. Nothing else has to change.
    /// </summary>
    public abstract class ClaimantUrge
    {
        /// <summary>Nothing it feels can outweigh this.</summary>
        protected const float AboveAll = 2f;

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

        /// <summary>Something for this arm to do about it. The arm with the lowest cost gets the job.</summary>
        public virtual bool TryFindWork(int arm, out ArmJob job, out float cost)
        {
            job = ArmJob.Hold;
            cost = 0f;
            return false;
        }

        /// <summary>Its hands start on this before it has climbed all the way there.</summary>
        public virtual bool WorksOnTheWay => false;
    }
}
