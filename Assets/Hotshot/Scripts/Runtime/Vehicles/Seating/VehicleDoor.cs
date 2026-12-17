using UnityEngine;
using Hotshot.Interaction;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// The way into one seat, with its own prompt: look at the driver's door and press E to drive,
    /// the passenger's door to ride. Put it on an empty child of the vehicle, placed on (or just inside) the
    /// door: that position is where the prompt points, unless Prompt Anchor is set.
    ///
    /// The seat itself is still managed by VehicleSeating on the vehicle root; this only asks it for one seat.
    /// </summary>
    public sealed class VehicleDoor : Interactable
    {
        [Tooltip("The seat this door leads to. Must also be listed in VehicleSeating.")]
        [SerializeField] private VehicleSeat seat;

        private VehicleSeating _seating;
        private int _index = -1;

        /// <summary>Which seat (VehicleSeating index) this door leads to, or -1 if it isn't set up.</summary>
        public int SeatIndex => _index;

        /// <summary>"Drive" for the driver's door, "Ride" for passengers. Override with Verb.</summary>
        protected override string DefaultVerb =>
            seat != null && seat.Role == VehicleSeat.SeatRole.Driver ? "Drive" : "Ride";

        private void Awake()
        {
            _seating = GetComponentInParent<VehicleSeating>();
            if (_seating == null)
                Debug.LogError($"[VehicleDoor] {name}: no VehicleSeating on the vehicle.", this);
            else if (seat == null)
                Debug.LogError($"[VehicleDoor] {name}: no Seat assigned.", this);
            else if ((_index = _seating.IndexOf(seat)) < 0)
                Debug.LogError($"[VehicleDoor] {name}: seat '{seat.name}' isn't listed in VehicleSeating.", this);
        }

        /// <summary>Show the prompt only if you could get in: not already seated, and this seat is free.</summary>
        public override bool CanInteractLocal(IInteractor interactor) => CanEnter(interactor);

        public override bool ServerCanInteract(IInteractor interactor, ulong clientId) => CanEnter(interactor);

        protected override void OnServerInteract(IInteractor interactor, ulong clientId, Vector3 point) =>
            _seating.ServerEnter(interactor, clientId, _index);

        private bool CanEnter(IInteractor interactor)
        {
            if (_index < 0) return false;
            var occupant = interactor.NetworkObject.GetComponent<ISeatOccupant>();
            return occupant != null && !occupant.IsSeated && _seating.IsFree(_index);
        }
    }
}
