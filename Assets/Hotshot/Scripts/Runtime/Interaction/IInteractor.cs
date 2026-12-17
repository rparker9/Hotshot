using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Interaction
{
    /// <summary>
    /// Whoever is using an Interactable: today a player's hands (CharacterInteraction), later maybe an AI.
    /// Interactables only see this, so the Interaction code never depends on the Player code.
    /// </summary>
    public interface IInteractor
    {
        /// <summary>The interactor's NetworkObject (its root). Use it to look up other components.</summary>
        NetworkObject NetworkObject { get; }

        /// <summary>Where the interactor stands, e.g. for picking the nearest free seat.</summary>
        Vector3 Position { get; }

        /// <summary>SERVER: start holding a pickup, by the given part (a ragdoll's limb; 0 for one-body things).</summary>
        void ServerPickUp(Pickup pickup, int part);

        /// <summary>SERVER: let go of whatever is held (nothing happens if hands are empty).</summary>
        void ServerDrop();
    }
}
