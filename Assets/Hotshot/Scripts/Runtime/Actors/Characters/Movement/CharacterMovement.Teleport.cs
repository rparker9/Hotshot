using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// Teleporting: the server puts a character somewhere else (the console's tp). Movement is the owner's, so the
    /// server asks the owner, and the owner moves it at the start of its next physics step: off any deck, stopped, and
    /// snapped there on every machine (NetworkTransform.Teleport) instead of sliding across the map.
    ///
    /// Seated, the motor is off: the move waits until the character is out (the server takes it out of its seat first),
    /// so it lands after the exit puts it by the door, not before.
    /// </summary>
    public sealed partial class CharacterMovement
    {
        private Vector3? _teleportTo;   // OWNER: where the next physics step puts us

        /// <summary>SERVER: put the character's feet here, stopped. The owner does the move.</summary>
        public void ServerTeleport(Vector3 position)
        {
            if (!IsServer)
            {
                Debug.LogError($"[CharacterMovement] {name}: ServerTeleport is server-only.", this);
                return;
            }
            if (IsOwner) _teleportTo = position;   // the host's own player, or an NPC
            else TeleportOwnerRpc(position);
        }

        [Rpc(SendTo.Owner)]
        private void TeleportOwnerRpc(NetPosition position) => _teleportTo = position;

        /// <summary>OWNER, before each physics step: a teleport waiting? Do it.</summary>
        private void ApplyTeleport()
        {
            if (!_teleportTo.HasValue) return;
            Vector3 to = _teleportTo.Value;
            _teleportTo = null;

            ForgetPlatform();
            _motor.BaseVelocity = Vector3.zero;
            _motor.SetPosition(to);

            if (TryGetComponent(out NetworkTransform netTransform) && netTransform.IsSpawned)
                netTransform.Teleport(to, transform.rotation, transform.localScale);
            else
                Debug.LogError($"[CharacterMovement] {name}: no spawned NetworkTransform to teleport; others will see it " +
                               "slide to the new spot.", this);
        }
    }
}
