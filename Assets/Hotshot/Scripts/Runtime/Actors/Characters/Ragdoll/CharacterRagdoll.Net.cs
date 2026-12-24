using System;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace Hotshot.Characters
{
    /// <summary>
    /// The ragdoll over the network. The server decides and simulates; the phase (down or up, which knockdown,
    /// and where and how they got up) is a small reliable NetworkVariable the server writes, here. While down, the
    /// server streams the pose separately, once per network tick, and every other machine (the owner too) plays it
    /// back (CharacterRagdoll.Pose.cs). So everyone sees the same fall, at the same delay as the truck that caused it.
    ///
    /// The root needs nothing special: the owner keeps it under the body while down (CharacterRagdoll.cs), so the
    /// NetworkTransform carries it as usual; the body is positioned in the world, so the root moving under it
    /// can't drag it.
    ///
    /// Other machines don't react to changes: every frame they compare their phase with the synced one and catch
    /// up (RemoteReconcile). A missed change, two changes in one tick, or joining late all end in the right phase.
    /// Knockdowns counts every knockdown, so a new one is never mistaken for the last.
    /// </summary>
    public sealed partial class CharacterRagdoll
    {
        public struct RagdollState : INetworkSerializable, IEquatable<RagdollState>
        {
            public bool Down;                // limp: down or dead
            public bool Dead;                // for good
            public ushort Knockdowns;        // how many times this character has gone down (wraps; only compared)
            public Vector3 GetUpPos;         // up again: where the root goes (the owner puts its controller there)
            public bool Teleported;          // up again somewhere else (no room, out of the world): snap, don't blend

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                // Every field is written or reset on every read: Netcode reads into the copy a client already has, so a
                // field left out would keep its old value (a respawned character stayed Dead on clients).
                serializer.SerializeValue(ref Down);
                serializer.SerializeValue(ref Knockdowns);
                serializer.SerializeValue(ref Dead);
                if (Down)
                {
                    if (serializer.IsReader)
                    {
                        GetUpPos = default;
                        Teleported = false;
                    }
                    return;
                }
                serializer.SerializeValue(ref GetUpPos);
                serializer.SerializeValue(ref Teleported);
            }

            public bool Equals(RagdollState o) =>
                Down == o.Down && Knockdowns == o.Knockdowns && Dead == o.Dead && (Down || (GetUpPos == o.GetUpPos && Teleported == o.Teleported));
            public override bool Equals(object obj) => obj is RagdollState o && Equals(o);
            public override int GetHashCode() => HashCode.Combine(Down, Knockdowns);
        }

        private readonly NetworkVariable<RagdollState> _state =
            new(writePerm: NetworkVariableWritePermission.Server);

        // Every machine: the knockdown we're showing (server: the latest one)
        private ushort _knockdowns;

        // Other machines
        private bool _warnedBoneCount;
        private int _missedKnockdowns;

        // ---- Server ----

        /// <summary>Server: down or dead (this knockdown), and the first pose right away.</summary>
        private void ServerSetDown()
        {
            _state.Value = new RagdollState { Down = true, Dead = _phase == Phase.Dead, Knockdowns = _knockdowns };
            ServerSendPose(force: true);
        }

        /// <summary>Server: up again at this spot (teleported: somewhere else, so others snap instead of blending).</summary>
        private void ServerSetUp(Vector3 getUpPos, bool teleported) =>
            _state.Value = new RagdollState { Down = false, Knockdowns = _knockdowns, GetUpPos = getUpPos, Teleported = teleported };

        /// <summary>The synced phase says down or dead. What the server checks requests against.</summary>
        public bool IsDownSynced => _ready && _state.Value.Down;

        // ---- Owner ----

        /// <summary>Owner: the root jumped far (getting up somewhere else): others snap there instead of sliding.</summary>
        private void OwnerTeleportRoot(Vector3 position)
        {
            if (TryGetComponent(out NetworkTransform netTransform) && netTransform.IsSpawned)
                netTransform.Teleport(position, transform.rotation, transform.localScale);
            else
                Debug.LogError($"[CharacterRagdoll] {name}: no spawned NetworkTransform to teleport; others will see the " +
                               "character slide to the get-up spot.", this);
        }

        // ---- Other machines ----

        /// <summary>
        /// Not the server, every frame: move to the server's phase if we aren't in it. Down there: be down (a new
        /// knockdown while we still show the last one just carries on). Up there: if we're still down, get up.
        /// </summary>
        private void RemoteReconcile()
        {
            RagdollState net = _state.Value;
            if (net.Dead)
            {
                if (_phase != Phase.Dead) SetPhase(Phase.Dead);   // from anything: dead is dead
                _knockdowns = net.Knockdowns;
                return;
            }
            if (net.Down)
            {
                if (_phase != Phase.Down) SetPhase(Phase.Down);
            }
            else if (_phase is Phase.Down or Phase.Dead)   // got up, revived or respawned
            {
                SetPhase(Phase.GettingUp);
            }
            else if (_phase == Phase.Up && net.Knockdowns != _knockdowns)
            {
                // The character went down and came back up between two of our frames' worth of updates: we never
                // showed it. Harmless (the NetworkTransform has the new spot), but worth seeing in the readout.
                _missedKnockdowns++;
            }
            _knockdowns = net.Knockdowns;
        }
    }
}
