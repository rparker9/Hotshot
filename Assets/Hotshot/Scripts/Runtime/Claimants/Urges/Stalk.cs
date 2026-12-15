using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// With nothing to eat and no one to go after, it keeps pace beside the truck, on one side of its own.
    /// The weakest urge (Weights.Idle): anything else it wants wins.
    /// </summary>
    public sealed class Stalk : ClaimantUrge
    {
        private const float Distance = 3f;   // m out from the truck's side

        private readonly float _angle;   // degrees round the truck, 0 = ahead

        public Stalk(ClaimantMind me) : base(me) => _angle = Random.value < 0.5f ? 100f : 260f;

        public override float Want() => Weights.Idle;

        public override void Act(float dt) => Me.Routes.RunRoundTo(_angle, Distance);
    }
}
