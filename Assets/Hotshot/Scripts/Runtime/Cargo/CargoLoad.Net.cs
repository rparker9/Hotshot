using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Cargo
{
    /// <summary>
    /// The network side of CargoLoad. Only the server's decisions are synced: which state it's in, and how far
    /// its straps are undone. CargoLoad.cs is where it goes and how it looks.
    /// </summary>
    public sealed partial class CargoLoad
    {
        private readonly NetworkVariable<CargoState> _netState = new(CargoState.Strapped);
        private readonly NetworkVariable<float> _netUndone = new(0f);

        public override void OnNetworkSpawn()
        {
            if (spot == null)
            {
                Debug.LogError($"[CargoLoad] {name}: no Spot on the vehicle, so it has nowhere to be.", this);
                return;
            }
            Enter(_netState.Value);   // joined late: start in whatever state it's in
        }

        /// <summary>Change state. Runs on every machine; only the server's counts, and the others follow it.</summary>
        private void Decide(CargoState next)
        {
            if (!IsServer) return;
            _netState.Value = next;
            Enter(next);
        }

        /// <summary>Every frame. Server: publish the straps. Others: catch up with the server.</summary>
        private void NetTick()
        {
            if (IsServer)
            {
                _netUndone.Value = Mathf.Floor(Undone * 50f) / 50f;   // in steps, so it isn't sent every tick
                return;
            }
            if (State != _netState.Value) Enter(_netState.Value);
            Undone = _netUndone.Value;
        }
    }
}