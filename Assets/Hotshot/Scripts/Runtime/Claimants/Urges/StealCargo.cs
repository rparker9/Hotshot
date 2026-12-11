using UnityEngine;
using Hotshot.Cargo;

namespace Hotshot.Claimants
{
    /// <summary>What it's here for: get aboard, climb to the cargo, pull its straps off and take it.</summary>
    public sealed class StealCargo : ClaimantUrge
    {
        private const int Carriers = 2;

        public StealCargo(ClaimantMind me) : base(me) { }

        /// <summary>
        /// A hand starts on a strap as soon as one is within its reach, wherever the body has got to; the others keep
        /// climbing. Its body can't be parked on an exact spot, and with arms this long it doesn't need to be.
        /// </summary>
        public override bool WorksOnTheWay => true;

        /// <summary>Always there, stronger with hunger, and hardest to turn away from when it nearly has it.</summary>
        public override float Want()
        {
            CargoLoad cargo = Me.Motor.Cargo;
            if (cargo.State != CargoState.Strapped) return 0.3f;   // in the air on its way back: wait for it
            float done = cargo.Undone;
            return 0.6f + 0.2f * Me.Feelings.Hunger + 0.3f * done * done;
        }

        public override void Act(float dt)
        {
            if (!Me.Motor.IsHolding)
            {
                Me.Routes.GetAboard();
                return;
            }

            CargoLoad cargo = Me.Motor.Cargo;
            if (cargo.State != CargoState.Strapped) return;
            if (Me.IsThinking) Me.Routes.ClimbTo(Me.Motor.Vehicle.InverseTransformPoint(cargo.Spot.position));

            // Hands only get anything done while they're touching what they work on.
            for (int i = 0; i < Me.Hands.Arms; i++)
            {
                ArmJob job = Me.Motor.Jobs[i];
                if (job.Kind == JobKind.Pull)
                {
                    if (!cargo.IsFastened(job.Strap)) Me.Hands.Give(i, TryFindWork(i, out ArmJob next, out _) ? next : ArmJob.Hold);
                    else if (Me.Body.IsTouching(i)) cargo.ServerLoosen(job.Strap, dt / Me.Profile.grip.pullTime);
                }
                else if (job.Kind == JobKind.Carry && Me.Body.IsTouching(i))
                {
                    cargo.ServerTake();
                    return;
                }
            }
        }

        /// <summary>The nearest strap it can reach, preferring ones with fewer hands on them. With none left, the cargo.</summary>
        public override bool TryFindWork(int arm, out ArmJob job, out float cost)
        {
            job = ArmJob.Hold;
            cost = float.MaxValue;
            CargoLoad cargo = Me.Motor.Cargo;
            if (!Me.Motor.IsHolding || cargo.State != CargoState.Strapped) return false;

            Vector3 from = Me.Body.Arm(arm).Root;
            float reach = Me.Body.Arm(arm).Length;

            if (!cargo.AnyFastened)
            {
                if (Me.Hands.Count(JobKind.Carry) >= Carriers) return false;
                cost = Vector3.Distance(from, cargo.PointOn(Vector3.zero));
                job = ArmJob.Carry;
                return cost < reach;
            }

            for (int s = 0; s < cargo.StrapCount; s++)
            {
                if (!cargo.IsFastened(s)) continue;
                float distance = Vector3.Distance(from, cargo.StrapPoint(s, from));
                if (distance > reach) continue;

                float crowding = 0f;
                for (int i = 0; i < Me.Hands.Arms; i++)
                    if (i != arm && Me.Motor.Jobs[i].Kind == JobKind.Pull && Me.Motor.Jobs[i].Strap == s) crowding += 0.6f;
                if (distance + crowding >= cost) continue;
                cost = distance + crowding;
                job = ArmJob.Pull(s);
            }
            return job.Kind == JobKind.Pull;
        }
    }
}