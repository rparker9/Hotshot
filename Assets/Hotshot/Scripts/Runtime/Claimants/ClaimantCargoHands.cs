using UnityEngine;
using Hotshot.Cargo;

namespace Hotshot.Claimants
{
    /// <summary>Where a hand goes when its job is the cargo: pulling at a strap, or carrying.</summary>
    public sealed class ClaimantCargoHands
    {
        private const float PullReach = 0.12f;   // m a strap gives each time it's yanked

        /// <summary>Moves the hand and returns the point it has to be touching to get anything done.</summary>
        public Vector3 Move(int index, ClaimantArm arm, CargoLoad cargo, ArmJob job)
        {
            if (job.Kind == JobKind.Carry)
            {
                Vector3 side = cargo.PointOn(new Vector3(index % 2 == 0 ? -0.5f : 0.5f, 0f, 0f));
                arm.ReachFor(side, 45f);
                return side;
            }

            // Yank, ease off, yank: each arm in its own time.
            Vector3 strap = cargo.StrapPoint(job.Strap, arm.Root);
            float yank = Mathf.Max(0f, Mathf.Sin(Time.time * (6f + index) + index * 2f));
            arm.ReachFor(strap + (arm.Root - strap).normalized * (PullReach * yank), 14f);
            return strap;
        }
    }
}