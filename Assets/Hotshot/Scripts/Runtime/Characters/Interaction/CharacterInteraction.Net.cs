using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.Interaction;

namespace Hotshot.Characters
{
    /// <summary>
    /// The network side of CharacterInteraction: the owner's requests (use, throw, carry target) and the server's
    /// checks and actions (reach, line of sight, picking up and dropping). CharacterInteraction.cs is the rest.
    /// </summary>
    public sealed partial class CharacterInteraction
    {
        // ============================================================
        // RPCs (server)
        // ============================================================

        [Rpc(SendTo.Server)]
        private void PrimaryActionServerRpc(NetworkBehaviourReference targetRef, NetPosition claimed)
        {
            if (_player.ServerRefuseWhileDown("using something")) return;
            if (targetRef.TryGet(out Interactable target))
            {
                Vector3 point = Vector3.zero;
                string refused = !IsUsable(target) ? "not usable (hands full?)"
                               : !target.ServerResolvePoint(claimed, out point) ? $"nothing there to use at {(Vector3)claimed}"
                               : ServerWhyCantReach(target, point);
                if (refused == null)
                {
                    target.ServerInteract(this, OwnerClientId, point);
                    return;
                }
                // The owner saw a target and the server said no: a desync worth knowing about.
                Debug.LogWarning($"[CharacterInteraction] SERVER refused {name} (client {OwnerClientId}) using " +
                                 $"{target.name}: {refused}", this);
            }

            ServerDrop(); // nothing usable in view: E lets go
        }

        /// <summary>Let go of a held use (a revive). Not refused while down: letting go is always fine.</summary>
        [Rpc(SendTo.Server)]
        private void ReleaseServerRpc(NetworkBehaviourReference targetRef)
        {
            if (targetRef.TryGet(out Interactable target)) target.ServerRelease(this, OwnerClientId);
        }

        [Rpc(SendTo.Server)]
        private void ThrowServerRpc()
        {
            if (_player.ServerRefuseWhileDown("a throw")) return;
            if (!ServerTryGetHeld(out Pickup held)) return;

            held.ServerThrow(OwnerClientId, _player.AimDirection);
            _player.ServerClearHeldObject();
        }

        [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable)]
        private void UpdateCarryTargetServerRpc(NetPosition target)
        {
            if (ServerTryGetHeld(out Pickup held))
                held.ServerUpdateTarget(OwnerClientId, target);
        }

        // ============================================================
        // SERVER API
        // ============================================================

        /// <summary>Called by Pickup when this character grabs it, at the point they pointed at.</summary>
        public void ServerPickUp(Pickup pickup, Vector3 point)
        {
            if (!RequireServer()) return;
            if (pickup == null) return;
            if (_player.IsHolding) return; // hands full

            Vector3 target = ServerEyePosition() + _player.AimDirection.normalized * carryDistance;

            var grip = new Pickup.Grip
            {
                Strength = strength,
                Firmness = firmness,
                BreakDistance = breakDistance,
                StrainTime = strainTime,
                ThrowSpeed = throwSpeed,
                ThrowPush = throwPush,
            };
            if (pickup.ServerTryHold(OwnerClientId, target, point, grip))
                _player.ServerSetHeldObject(pickup.NetworkObject);
        }

        /// <summary>Let go of whatever this character holds (e.g. when getting into a seat).</summary>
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

        /// <summary>
        /// SERVER: null if our eye is within the target's Interact Range (+ slack) of the point with line of sight;
        /// otherwise why not.
        /// </summary>
        private string ServerWhyCantReach(Interactable target, Vector3 point)
        {
            if (target == null) return "no target";

            Vector3 eyePos = ServerEyePosition();
            float range = target.InteractRange + serverRangeSlack;
            float distance = Vector3.Distance(point, eyePos);
            if (distance > range)
                return $"out of range ({distance:0.00} m > {range:0.00} m; server eye {eyePos}, root {transform.position})";

            return CanSee(eyePos, target, point, out Collider blocker)
                ? null
                : $"no line of sight (blocked by {(blocker != null ? $"{blocker.name}, layer {LayerMask.LayerToName(blocker.gameObject.layer)}" : "?")})";
        }

        private Vector3 ServerEyePosition() => eye.Position;
    }
}