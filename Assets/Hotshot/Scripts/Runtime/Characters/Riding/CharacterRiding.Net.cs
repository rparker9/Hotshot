using KinematicCharacterController;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Vehicles;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// The network side of CharacterRiding: the owner's requests (driving, headlights, getting out) and what the
    /// server does with them. CharacterRiding.cs is the riding itself.
    /// </summary>
    public sealed partial class CharacterRiding
    {
        // ============================================================
        // RPCs
        // ============================================================

        [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable)]
        private void DriverInputServerRpc(float throttle, float steer, bool brake, float handbrake, bool drift)
        {
            if (_vehicle != null)
                _vehicle.ServerDriverInput(OwnerClientId, throttle, steer, brake, handbrake, drift);
        }

        [Rpc(SendTo.Server)]
        private void ToggleHeadlightsServerRpc()
        {
            if (_vehicle != null)
                _vehicle.ServerToggleHeadlights(OwnerClientId);
        }

        [Rpc(SendTo.Server)]
        private void ToggleParkServerRpc()
        {
            if (_vehicle != null)
                _vehicle.ServerTogglePark(OwnerClientId);
        }

        [Rpc(SendTo.Server)]
        private void ExitServerRpc()
        {
            VehicleSeating vehicle = _player.SeatVehicle;
            if (vehicle != null) vehicle.ServerExit(_player);
            else _player.ServerClearSeat();
        }
    }
}
