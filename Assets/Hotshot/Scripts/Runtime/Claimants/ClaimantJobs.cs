namespace Hotshot.Claimants
{
    /// <summary>What one arm is for right now.</summary>
    public enum JobKind { Hold, Slipped, Carry, Pull, Severed, Grab }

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

        /// <summary>Grab the person it's after (ClaimantMotor.Prey).</summary>
        public static ArmJob Grab => new(JobKind.Grab);
        /// <summary>Shot off. The one job it never gets back from.</summary>
        public static ArmJob Severed => new(JobKind.Severed);

        private const uint GrabCode = 14;
        private const uint SeveredCode = 15;

        // As a number from 0 to 15, so every arm's job fits in one synced value.
        internal uint Code => Kind switch
        {
            JobKind.Pull => (uint)(3 + Strap),
            JobKind.Grab => GrabCode,
            JobKind.Severed => SeveredCode,
            _ => (uint)Kind,
        };
        internal static ArmJob FromCode(uint code) => code switch
        {
            < 3 => new ArmJob((JobKind)code),
            GrabCode => Grab,
            SeveredCode => Severed,
            _ => Pull((int)code - 3),
        };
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

        /// <summary>Every arm it still has holds on, apart from any that have the cargo.</summary>
        public ClaimantJobs AllHolding(int arms, bool hasCargo)
        {
            ClaimantJobs jobs = default;
            for (int i = 0; i < arms; i++)
            {
                JobKind kind = this[i].Kind;
                if (kind == JobKind.Severed || (hasCargo && kind == JobKind.Carry)) jobs[i] = this[i];
            }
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