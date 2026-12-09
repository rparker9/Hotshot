using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Cargo
{
    /// <summary>
    /// The network side of CargoLoad. Only the server's decisions are synced: which state it's in, and how far
    /// each strap is undone. CargoLoad.cs is where it goes and how it looks.
    /// </summary>
    public sealed partial class CargoLoad
    {
        private readonly NetworkVariable<CargoState> _netState = new(CargoState.Strapped);
        private readonly NetworkVariable<uint> _netStraps = new(0u);   // four bits per strap: 0 tight .. 15 off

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
                uint bits = 0;
                for (int i = 0; i < _undone.Length; i++) bits |= (uint)Mathf.FloorToInt(_undone[i] * 15f) << (i * 4);
                _netStraps.Value = bits;   // only sent when it changes
                return;
            }
            if (State != _netState.Value) Enter(_netState.Value);
            for (int i = 0; i < _undone.Length; i++) _undone[i] = ((_netStraps.Value >> (i * 4)) & 15u) / 15f;
        }
    }
}