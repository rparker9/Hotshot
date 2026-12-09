namespace Hotshot.Claimants
{
    /// <summary>What one arm is for right now.</summary>
    public enum JobKind { Hold, Slipped, Carry, Pull }

    /// <summary>An arm's job. Pull has a strap; the others don't.</summary>
    public readonly struct ArmJob
    {
        public readonly JobKind Kind;
        public readonly int Strap;

        private ArmJob(JobKind kind, int strap = 0)
        {
            Kind = kind;
            Strap = strap;
        }

        /// <summary>Hold on to the truck.</summary>
        public static ArmJob Hold => new(JobKind.Hold);
        /// <summary>Lost its grip: flailing for a moment.</summary>
        public static ArmJob Slipped => new(JobKind.Slipped);
        /// <summary>Take the cargo, and keep hold of it.</summary>
        public static ArmJob Carry => new(JobKind.Carry);
        /// <summary>Pull at a strap.</summary>
        public static ArmJob Pull(int strap) => new(JobKind.Pull, strap);

        // As a number from 0 to 15, so every arm's job fits in one synced value.
        internal uint Code => Kind == JobKind.Pull ? (uint)(3 + Strap) : (uint)Kind;
        internal static ArmJob FromCode(uint code) => code < 3 ? new ArmJob((JobKind)code) : Pull((int)code - 3);
    }

    /// <summary>Every arm's job, four bits each. Default: all of them hold on.</summary>
    public struct ClaimantJobs
    {
        public uint Bits;

        public ArmJob this[int arm]
        {
            get => ArmJob.FromCode((Bits >> (arm * 4)) & 15u);
            set => Bits = (Bits & ~(15u << (arm * 4))) | (value.Code << (arm * 4));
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