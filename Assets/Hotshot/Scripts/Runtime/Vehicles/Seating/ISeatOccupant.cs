using Unity.Netcode;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Something that can sit in a VehicleSeat. The seat assignment is synced state that lives on the
    /// occupant (today the Player's CharacterRoot); the server writes it through this interface, so the
    /// Vehicles code never depends on the Player code.
    /// </summary>
    public interface ISeatOccupant
    {
        ulong OwnerClientId { get; }
        bool IsSeated { get; }

        /// <summary>Which seat of the vehicle, or -1 when not seated.</summary>
        int CurrentSeatIndex { get; }

        /// <summary>The vehicle's NetworkObject while seated.</summary>
        bool TryGetVehicle(out NetworkObject vehicle);

        /// <summary>SERVER: record that the occupant now sits in this vehicle's seat.</summary>
        void ServerSetSeat(NetworkObject vehicle, int seatIndex);

        /// <summary>SERVER: record that the occupant is no longer seated.</summary>
        void ServerClearSeat();
    }
}
