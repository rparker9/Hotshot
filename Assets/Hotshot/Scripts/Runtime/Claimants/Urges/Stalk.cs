using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// PLACEHOLDER until it can eat: with nothing better to do, it keeps pace beside the truck, on one side of its own.
    /// The weakest urge: anything else it wants wins. The Feed urge replaces it.
    /// </summary>
    public sealed class Stalk : ClaimantUrge
    {
        private const float Idle = 0.05f;
        private const float Distance = 3f;   // m out from the truck's side

        private readonly float _angle;   // degrees round the truck, 0 = ahead

        public Stalk(ClaimantMind me) : base(me) => _angle = Random.value < 0.5f ? 100f : 260f;

        public override float Want() => Idle;

        public override void Act(float dt) => Me.Routes.RunRoundTo(_angle, Distance);
    }
}
