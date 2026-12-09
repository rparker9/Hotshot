using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// The network side of ClaimantMotor. Only the server's decisions are synced (the state, the mood, and the
    /// strain on its grip). Every machine does the moving itself, beside its own copy of the vehicle, so the claimant
    /// never trails the truck you see. ClaimantMotor.cs is the movement.
    /// </summary>
    public sealed partial class ClaimantMotor
    {
        private readonly NetworkVariable<ClaimantState> _netState = new(ClaimantState.Running);
        private readonly NetworkVariable<ClaimantMood> _netMood = new(ClaimantMood.Drawn);
        private readonly NetworkVariable<float> _netStrain = new(0f);

        public override void OnNetworkSpawn()
        {
            if (TryGetComponent(out ClaimantMind mind)) mind.enabled = IsServer;   // only the server decides
            else Debug.LogError($"[ClaimantMotor] {name}: no ClaimantMind, so it will only ever run.", this);

            Mood = _netMood.Value;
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

        /// <summary>SERVER: what it's after now.</summary>
        public void ServerSetMood(ClaimantMood mood)
        {
            if (!RequireServer()) return;
            _netMood.Value = mood;
            Mood = mood;
        }

        /// <summary>Every frame. Server: publish the strain. Others: catch up with the server.</summary>
        private void NetTick(float dt)
        {
            if (IsServer)
            {
                _netStrain.Value = Mathf.Round(Strain * 20f) / 20f;   // in steps, so it isn't sent every tick
                return;
            }
            Mood = _netMood.Value;
            if (State != _netState.Value) Enter(_netState.Value);
            Strain = Mathf.Lerp(Strain, _netStrain.Value, 1f - Mathf.Exp(-10f * dt));
        }
    }
}