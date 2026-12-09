using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// The network side of ClaimantMotor. Only the server's decisions are synced: which state it's in, and what
    /// each arm is for. Every machine does the moving itself, beside its own copy of the vehicle, so the claimant
    /// never trails the truck you see. ClaimantMotor.cs is the movement.
    /// </summary>
    public sealed partial class ClaimantMotor
    {
        private readonly NetworkVariable<ClaimantState> _netState = new(ClaimantState.Running);
        private readonly NetworkVariable<uint> _netJobs = new(0u);

        public override void OnNetworkSpawn()
        {
            if (TryGetComponent(out ClaimantMind mind)) mind.enabled = IsServer;   // only the server decides
            else Debug.LogError($"[ClaimantMotor] {name}: no ClaimantMind, so it will only ever run.", this);

            Begin(_netState.Value);   // joined late: start in whatever it's doing
        }

        /// <summary>
        /// Change state. The movement calls this on every machine; only the server's counts, and the others
        /// follow it (NetTick).
        /// </summary>
        private void Decide(ClaimantState next)
        {
            if (!IsServer) return;
            _netState.Value = next;
            Enter(next);
        }

        /// <summary>Every frame. Server: publish the arms' jobs. Others: catch up with the server.</summary>
        private void NetTick()
        {
            if (IsServer)
            {
                _netJobs.Value = Jobs.Bits;   // only sent when it changes
                return;
            }
            if (State != _netState.Value) Enter(_netState.Value);
            Jobs = new ClaimantJobs { Bits = _netJobs.Value };
        }
    }
}