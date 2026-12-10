namespace Hotshot.Claimants
{
    /// <summary>
    /// It has the cargo, or it has had enough. Either way nothing else matters: off the truck, home to its den, and there
    /// it stays.
    /// </summary>
    public sealed class GoHome : ClaimantUrge
    {
        private const float LiftTime = 0.5f;      // s to get the cargo up before it jumps off with it
        private const float NoDenDistance = 70f;  // m out from the truck, if it has no den to go to

        private float _carriedFor;   // s

        public GoHome(ClaimantMind me) : base(me) { }

        public override float Want() => Me.Motor.HasCargo || Me.Wounds.HasHadEnough ? AboveAll : 0f;

        public override void Begin() => _carriedFor = 0f;

        public override void Act(float dt)
        {
            if (Me.Motor.HasCargo)
            {
                Me.Hands.KeepCarrying();
                _carriedFor += dt;
                if (Me.Motor.IsHolding && _carriedFor < LiftTime) return;
            }

            if (Me.Motor.HasDen) Me.Motor.ServerGo(ClaimantGoal.Den);
            else Me.Routes.RunRoundTo(180f, NoDenDistance);   // the motor has reported it
        }
    }
}
