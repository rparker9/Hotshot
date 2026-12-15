namespace Hotshot.Claimants
{
    /// <summary>What one tentacle is for right now.</summary>
    public enum JobKind { Hold, Slipped, Grab, Severed, Eat }

    /// <summary>An tentacle's job.</summary>
    public readonly struct TentacleJob
    {
        public readonly JobKind Kind;

        private TentacleJob(JobKind kind) => Kind = kind;

        /// <summary>Hold on to the truck.</summary>
        public static TentacleJob Hold => new(JobKind.Hold);
        /// <summary>Lost its grip: flailing for a moment.</summary>
        public static TentacleJob Slipped => new(JobKind.Slipped);
        /// <summary>Grab the person it's after (ClaimantMotor.Prey).</summary>
        public static TentacleJob Grab => new(JobKind.Grab);
        /// <summary>Take hold of the food it's eating (ClaimantBiomass.Meal) and drag it in.</summary>
        public static TentacleJob Eat => new(JobKind.Eat);
        /// <summary>Shot off. The one job it never gets back from.</summary>
        public static TentacleJob Severed => new(JobKind.Severed);

        // As a number from 0 to 15, so every tentacle's job fits in one synced value.
        internal uint Code => (uint)Kind;
        internal static TentacleJob FromCode(uint code) => new((JobKind)code);
    }

    /// <summary>Every tentacle's job, four bits each (up to 16 tentacles). Default: all of them hold on.</summary>
    public struct ClaimantJobs
    {
        public const int Most = 16;
        public ulong Bits;

        public TentacleJob this[int tentacle]
        {
            get => TentacleJob.FromCode((uint)((Bits >> (tentacle * 4)) & 15ul));
            set => Bits = (Bits & ~(15ul << (tentacle * 4))) | ((ulong)value.Code << (tentacle * 4));
        }

        /// <summary>Every tentacle it still has holds on.</summary>
        public ClaimantJobs AllHolding(int tentacles)
        {
            ClaimantJobs jobs = default;
            for (int i = 0; i < tentacles; i++)
                if (this[i].Kind == JobKind.Severed) jobs[i] = this[i];
            return jobs;
        }

        public int Count(JobKind kind, int tentacles)
        {
            int count = 0;
            for (int i = 0; i < tentacles; i++)
                if (this[i].Kind == kind) count++;
            return count;
        }
    }
}
