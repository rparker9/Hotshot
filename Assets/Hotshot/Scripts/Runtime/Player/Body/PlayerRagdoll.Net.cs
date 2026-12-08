using System;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace Hotshot.Player
{
    /// <summary>
    /// The ragdoll over the network. Only the owner simulates it. The phase (down or up, and which knockdown) is
    /// a small reliable NetworkVariable, here. While down, the owner streams the pose separately, once per network
    /// tick, and other machines play it back (PlayerRagdoll.Pose.cs). So everyone sees the same fall, and nothing
    /// on another machine can drag or push the body (or the truck).
    ///
    /// The root itself needs nothing special: the owner keeps it under the body while down (PlayerRagdoll.cs), so
    /// the NetworkTransform carries it there as usual, and other machines' bodies are out in the world while down,
    /// so the root moving under them can't drag them.
    ///
    /// Other machines don't react to changes: every frame they compare their phase with the synced one and catch
    /// up (RemoteReconcile). A missed change, two changes in one tick, or joining late all end in the right phase.
    /// Knockdowns counts every knockdown, so a new one is never mistaken for the last.
    /// </summary>
    public sealed partial class PlayerRagdoll
    {
        public struct RagdollState : INetworkSerializable, IEquatable<RagdollState>
        {
            public bool Down;
            public ushort Knockdowns;        // how many times the owner has gone down (wraps; only compared)
            public bool Teleported;          // up again somewhere else (no room, out of the world): don't blend

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref Down);
                serializer.SerializeValue(ref Knockdowns);
                serializer.SerializeValue(ref Teleported);
            }

            public bool Equals(RagdollState o) => Down == o.Down && Knockdowns == o.Knockdowns && Teleported == o.Teleported;
            public override bool Equals(object obj) => obj is RagdollState o && Equals(o);
            public override int GetHashCode() => HashCode.Combine(Down, Knockdowns, Teleported);
        }

        private readonly NetworkVariable<RagdollState> _state =
            new(writePerm: NetworkVariableWritePermission.Owner);

        // Every machine: the knockdown we're showing (owner: the latest one)
        private ushort _knockdowns;

        // Other machines
        private bool _warnedBoneCount;
        private int _missedKnockdowns;

        // ---- Owner ----

        /// <summary>Owner: down (this knockdown), and the first pose right away.</summary>
        private void OwnerSetDown()
        {
            _state.Value = new RagdollState { Down = true, Knockdowns = _knockdowns };
            OwnerSendPose(force: true);
        }

        /// <summary>Owner: up again (teleported: somewhere else, so others snap instead of blending).</summary>
        private void OwnerSetUp(bool teleported) =>
            _state.Value = new RagdollState { Down = false, Knockdowns = _knockdowns, Teleported = teleported };

        /// <summary>Owner: the root jumped far (getting up somewhere else): others snap there instead of sliding.</summary>
        private void OwnerTeleportRoot(Vector3 position)
        {
            if (TryGetComponent(out NetworkTransform netTransform) && netTransform.IsSpawned)
                netTransform.Teleport(position, transform.rotation, transform.localScale);
            else
                Debug.LogError($"[PlayerRagdoll] {name}: no spawned NetworkTransform to teleport; others will see the " +
                               "player slide to the get-up spot.", this);
        }

        // ---- Server ----

        /// <summary>The owner's latest word: knocked down. What the server checks requests against.</summary>
        public bool IsDownSynced => _ready && _state.Value.Down;

        /// <summary>SERVER: a new knockdown drops whatever the player is carrying.</summary>
        private void ServerOnStateChanged(RagdollState previous, RagdollState current)
        {
            // By the counter, so a knockdown and get-up arriving together still count.
            if (current.Knockdowns == previous.Knockdowns) return;
            if (_player.Interaction != null) _player.Interaction.ServerDrop();
        }

        // ---- Other machines ----

        /// <summary>
        /// Other machines, every frame: move to the owner's phase if we aren't in it. Down there: be down (a new
        /// knockdown while we still show the last one just carries on). Up there: if we're still down, get up.
        /// </summary>
        private void RemoteReconcile()
        {
            RagdollState net = _state.Value;
            if (net.Down)
            {
                if (_phase != Phase.Down) SetPhase(Phase.Down);
            }
            else if (_phase == Phase.Down)
            {
                SetPhase(Phase.GettingUp);
            }
            else if (_phase == Phase.Up && net.Knockdowns != _knockdowns)
            {
                // The owner went down and came back up between two of our frames' worth of updates: we never
                // showed it. Harmless (the NetworkTransform has the new spot), but worth seeing in the readout.
                _missedKnockdowns++;
            }
            _knockdowns = net.Knockdowns;
        }
    }
}
