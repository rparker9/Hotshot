namespace Hotshot.Claimants
{
    /// <summary>Frightened: off the truck and well behind it, until the fright wears off.</summary>
    public sealed class KeepAway : ClaimantUrge
    {
        private const float Distance = 14f;   // m out from the truck

        public KeepAway(ClaimantMind me) : base(me) { }

        private bool _scaredOff;

        /// <summary>It takes a real fright to scare it off, but once it's off it stays off until it has calmed down.</summary>
        public override float Want()
        {
            float fear = Me.Feelings.Fear;
            if (fear <= 0f) return 0f;
            return _scaredOff ? 0.55f + 0.55f * fear : fear;
        }

        public override void End() => _scaredOff = false;

        public override void Begin()
        {
            _scaredOff = true;
            if (Me.Motor.IsHolding) Me.Routes.RememberThisSpot();
        }

        public override void Act(float dt) => Me.Routes.RunRoundTo(180f, Distance);
    }
}
