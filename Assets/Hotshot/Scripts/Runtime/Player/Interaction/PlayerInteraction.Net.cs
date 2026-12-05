using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.Interaction;

namespace Hotshot.Player
{
    /// <summary>
    /// The network side of PlayerInteraction: the owner's requests (use, throw, carry target) and the server's
    /// checks and actions (reach, line of sight, picking up and dropping). PlayerInteraction.cs is the rest.
    /// </summary>
    public sealed partial class PlayerInteraction
    {
        // ============================================================
        // RPCs (server)
        // ============================================================

        [Rpc(SendTo.Server)]
        private void PrimaryActionServerRpc(NetworkBehaviourReference targetRef)
        {
            if (targetRef.TryGet(out Interactable target) && IsUsable(target) && ServerCanReach(target))
            {
                target.ServerInteract(this, OwnerClientId);
                return;
            }

            ServerDrop(); // nothing usable in view: E lets go
        }

        [Rpc(SendTo.Server)]
        private void ThrowServerRpc()
        {
            if (!ServerTryGetHeld(out Pickup held)) return;

            held.ServerThrow(OwnerClientId, _player.AimDirection.normalized * throwImpulse);
            _player.ServerClearHeldObject();
        }

        [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable)]
        private void UpdateCarryTargetServerRpc(NetPosition target)
        {
            if (ServerTryGetHeld(out Pickup held))
                held.ServerUpdateTarget(OwnerClientId, target, _player.AimYaw);
        }

        // ============================================================
        // SERVER API
        // ============================================================

        /// <summary>Called by Pickup when this player uses it.</summary>
        public void ServerPickUp(Pickup pickup)
        {
            if (!RequireServer()) return;
            if (pickup == null) return;
            if (_player.IsHolding) return; // hands full

            Vector3 target = ServerEyePosition() + _player.AimDirection.normalized * carryDistance;

            if (pickup.ServerTryHold(OwnerClientId, target, _player.AimYaw))
                _player.ServerSetHeldObject(pickup.NetworkObject);
        }

        /// <summary>Let go of whatever this player holds (e.g. when getting into a seat).</summary>
        public void ServerDrop()
        {
            if (!RequireServer()) return;

            if (ServerTryGetHeld(out Pickup held))
                held.ServerRelease();

            _player.ServerClearHeldObject();
        }

        /// <summary>The held Pickup, if we still hold it. Clears stale state otherwise.</summary>
        private bool ServerTryGetHeld(out Pickup held)
        {
            held = null;
            NetworkObject obj = _player.Held;
            if (obj == null) return false;

            held = obj.GetComponent<Pickup>();
            if (held != null && held.HolderClientId.Value == OwnerClientId) return true;

            _player.ServerClearHeldObject(); // the object was released some other way
            held = null;
            return false;
        }

        /// <summary>SERVER: our eye is within the target's Interact Range (+ slack) of its PromptPoint, with line of sight.</summary>
        private bool ServerCanReach(Interactable target)
        {
            if (target == null) return false;

            Vector3 eyePos = ServerEyePosition();
            float range = target.InteractRange + serverRangeSlack;
            if ((target.PromptPoint - eyePos).sqrMagnitude > range * range) return false;

            return CanSee(eyePos, target);
        }

        private Vector3 ServerEyePosition() => eye.Position;
    }
}
