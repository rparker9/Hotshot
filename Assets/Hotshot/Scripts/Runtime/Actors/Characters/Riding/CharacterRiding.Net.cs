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
        private void DriverInputServerRpc(float throttle, float steer, bool brake, float handbrake, bool drift, bool jump, bool boost)
        {
            if (_vehicle != null)
                _vehicle.ServerDriverInput(OwnerClientId, throttle, steer, brake, handbrake, drift, jump, boost);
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
            if (vehicle != null && vehicle.ServerTakeTheWheel(_player)) return;   // nobody's driving: slide over instead
            if (vehicle != null) vehicle.ServerExit(_player);
            else _player.ServerClearSeat();
        }

        // ============================================================
        // PULLED OUT
        // ============================================================

        private const float PulledOutHeight = 0.5f;   // m above the exit point: through the window, not along the ground

        /// <summary>
        /// SERVER: dragged out of the vehicle. Puts the body outside its door, so it can be knocked down there
        /// (CharacterRagdoll.ServerKnockDown) instead of inside the cab. False if they aren't in a seat.
        /// </summary>
        /// <param name="wayOut">Flat, out through their door (world).</param>
        public bool ServerPullOut(out Vector3 wayOut)
        {
            wayOut = Vector3.zero;
            if (!IsServer)
            {
                Debug.LogError($"[CharacterRiding] {name}: ServerPullOut is server-only.", this);
                return false;
            }

            VehicleSeating vehicle = _player.SeatVehicle;
            VehicleSeat seat = vehicle != null ? vehicle.GetSeat(_player.SeatIndex) : null;
            if (seat == null) return false;

            Vector3 outside = seat.ExitPoint.position + seat.transform.up * PulledOutHeight;
            wayOut = Vector3.ProjectOnPlane(outside - seat.transform.position, Vector3.up).normalized;

            vehicle.ServerPullOut(_player);
            ResolveSeat();   // now, not in LateTick: it switches the controller on, and the knockdown has to come after
            if (IsOwner && _motor != null) _motor.SetPosition(outside);
            else transform.position = outside;   // only for this moment: the ragdoll starts from the bones under it
            return true;
        }
    }
}