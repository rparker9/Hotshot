namespace Hotshot.Claimants
{
    /// <summary>What one arm is for right now.</summary>
    public enum JobKind { Hold, Slipped, Grab, Severed, Eat }

    /// <summary>An arm's job.</summary>
    public readonly struct ArmJob
    {
        public readonly JobKind Kind;

        private ArmJob(JobKind kind) => Kind = kind;

        /// <summary>Hold on to the truck.</summary>
        public static ArmJob Hold => new(JobKind.Hold);
        /// <summary>Lost its grip: flailing for a moment.</summary>
        public static ArmJob Slipped => new(JobKind.Slipped);
        /// <summary>Grab the person it's after (ClaimantMotor.Prey).</summary>
        public static ArmJob Grab => new(JobKind.Grab);
        /// <summary>Take hold of the food it's eating (ClaimantMotor.Meal) and drag it in.</summary>
        public static ArmJob Eat => new(JobKind.Eat);
        /// <summary>Shot off. The one job it never gets back from.</summary>
        public static ArmJob Severed => new(JobKind.Severed);

        // As a number from 0 to 15, so every arm's job fits in one synced value.
        internal uint Code => (uint)Kind;
        internal static ArmJob FromCode(uint code) => new((JobKind)code);
    }

    /// <summary>Every tentacle's job, four bits each (up to 16 tentacles). Default: all of them hold on.</summary>
    public struct ClaimantJobs
    {
        public const int Most = 16;
        public ulong Bits;

        public ArmJob this[int arm]
        {
            get => ArmJob.FromCode((uint)((Bits >> (arm * 4)) & 15ul));
            set => Bits = (Bits & ~(15ul << (arm * 4))) | ((ulong)value.Code << (arm * 4));
        }

        /// <summary>Every arm it still has holds on.</summary>
        public ClaimantJobs AllHolding(int arms)
        {
            ClaimantJobs jobs = default;
            for (int i = 0; i < arms; i++)
                if (this[i].Kind == JobKind.Severed) jobs[i] = this[i];
            return jobs;
        }

        public int Count(JobKind kind, int arms)
        {
            int count = 0;
            for (int i = 0; i < arms; i++)
                if (this[i].Kind == kind) count++;
            return count;
        }
    }
}
