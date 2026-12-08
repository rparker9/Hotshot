using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.Interaction;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// SERVER-AUTHORITATIVE seat manager for a vehicle. Goes on the vehicle root (same NetworkObject).
    /// Getting in goes through a VehicleDoor (one per seat, each with its own prompt), which asks this to
    /// put you in its seat.
    ///
    /// The server decides who sits where and writes it to the occupant (ISeatOccupant, the Player's
    /// CharacterRoot); every machine then places seated players locally (the Player's CharacterRiding).
    ///
    /// While a driver is seated, this is the vehicle's control source: it hands the
    /// vehicle the driver's latest input. No driver = the vehicle parks.
    /// </summary>
    public sealed class VehicleSeating : NetBehaviour, IVehicleControlSource
    {
        [SerializeField] private VehicleSeat[] seats;

        /// <summary>Client id in each seat (ulong.MaxValue = empty). Index matches the seats array.</summary>
        public NetworkList<ulong> Occupants { get; private set; }

        private const ulong Empty = ulong.MaxValue;
        private Vehicle _vehicle;
        private VehicleControls _driverControls;
        private bool _warnedNoDrift;

        public VehicleSeat GetSeat(int index) => index >= 0 && index < seats.Length ? seats[index] : null;

        public int SeatCount => seats.Length;

        /// <summary>This seat's index in the seats list, or -1 if it isn't listed.</summary>
        public int IndexOf(VehicleSeat seat) => System.Array.IndexOf(seats, seat);

        /// <summary>Nobody in this seat. Works on every machine (Occupants is synced).</summary>
        public bool IsFree(int seat) =>
            seat >= 0 && seat < seats.Length && seat < Occupants.Count && Occupants[seat] == Empty;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake()
        {
            Occupants = new NetworkList<ulong>();
            _vehicle = GetComponent<Vehicle>();
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;

            Occupants.Clear();
            for (int i = 0; i < seats.Length; i++)
                Occupants.Add(Empty);

            NetworkManager.OnClientDisconnectCallback += OnClientDisconnected;
        }

        public override void OnNetworkDespawn()
        {
            if (IsServer && NetworkManager != null)
                NetworkManager.OnClientDisconnectCallback -= OnClientDisconnected;
        }

        // ============================================================
        // SERVER API
        // ============================================================

        /// <summary>SERVER: put someone in a specific seat (from its VehicleDoor), if it's free and they aren't seated.</summary>
        public void ServerEnter(IInteractor interactor, ulong clientId, int seat)
        {
            if (!RequireServer()) return;
            if (!IsFree(seat) || seats[seat] == null) return;

            var occupant = interactor.NetworkObject.GetComponent<ISeatOccupant>();
            if (occupant == null || occupant.IsSeated) return;

            interactor.ServerDrop(); // hands must be free to ride
            Occupants[seat] = clientId;
            occupant.ServerSetSeat(NetworkObject, seat);

            if (seats[seat].Role == VehicleSeat.SeatRole.Driver)
                TakeControls();
        }

        public void ServerExit(ISeatOccupant occupant)
        {
            if (!RequireServer()) return;
            if (occupant == null) return;

            int seat = occupant.CurrentSeatIndex;
            if (seat >= 0 && seat < seats.Length && Occupants[seat] == occupant.OwnerClientId)
            {
                Occupants[seat] = Empty;
                if (seats[seat].Role == VehicleSeat.SeatRole.Driver)
                    ReleaseControls();
            }

            occupant.ServerClearSeat();
        }

        /// <summary>Driver input from the driver's machine (the Player's CharacterRiding). Ignored unless that client is in a driver seat.</summary>
        public void ServerDriverInput(ulong clientId, float throttle, float steer, bool brake, float handbrake, bool drift)
        {
            if (!RequireServer()) return;
            if (!IsDriver(clientId)) return;
            _driverControls = new VehicleControls(throttle, steer, brake ? 1f : 0f, handbrake, drift);

            if (drift && !_warnedNoDrift && _vehicle.GetModule<VehicleHandling>() == null)
            {
                _warnedNoDrift = true;
                Debug.LogWarning($"[VehicleSeating] {name}: the drift button was pressed but there's no VehicleHandling module, so nothing happens. Add one to the vehicle.", this);
            }
        }

        /// <summary>Headlight toggle from the driver's machine. Ignored unless that client is in a driver seat.</summary>
        public void ServerToggleHeadlights(ulong clientId)
        {
            if (!RequireServer()) return;
            if (!IsDriver(clientId)) return;

            var lights = _vehicle.GetModule<VehicleLights>();
            if (lights == null)
            {
                Debug.LogError($"[VehicleSeating] {name}: no VehicleLights module, so headlights can't toggle.", this);
                return;
            }
            lights.ServerToggleHeadlights();
        }

        /// <summary>Park toggle (double-tap brake) from the driver's machine. Ignored unless that client is in a driver seat.</summary>
        public void ServerTogglePark(ulong clientId)
        {
            if (!RequireServer()) return;
            if (!IsDriver(clientId)) return;

            var brakes = _vehicle.GetModule<VehicleHandling>();
            if (brakes == null)
            {
                Debug.LogError($"[VehicleSeating] {name}: no VehicleHandling module, so the vehicle can't park.", this);
                return;
            }
            brakes.ServerTogglePark();
        }

        /// <summary>IVehicleControlSource: called by the vehicle every physics step.</summary>
        public VehicleControls GetControls() => _driverControls;

        // ============================================================
        // HELPERS
        // ============================================================

        private bool IsDriver(ulong clientId)
        {
            for (int i = 0; i < seats.Length; i++)
                if (Occupants[i] == clientId && seats[i].Role == VehicleSeat.SeatRole.Driver)
                    return true;
            return false;
        }

        private void TakeControls()
        {
            _driverControls = default; // a new driver starts with no input
            if (_vehicle != null) _vehicle.ServerSetControlSource(this);
        }

        private void ReleaseControls()
        {
            // No source: the vehicle parks (brake on).
            _driverControls = default;
            if (_vehicle != null) _vehicle.ServerClearControlSource(this);
        }

        private void OnClientDisconnected(ulong clientId)
        {
            for (int i = 0; i < Occupants.Count; i++)
            {
                if (Occupants[i] != clientId) continue;

                Occupants[i] = Empty;
                if (seats[i].Role == VehicleSeat.SeatRole.Driver)
                    ReleaseControls();
            }
        }
    }
}
