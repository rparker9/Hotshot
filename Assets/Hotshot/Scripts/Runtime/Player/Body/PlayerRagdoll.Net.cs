using System;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace Hotshot.Player
{
    /// <summary>
    /// The ragdoll over the network. Only the owner simulates it. While down, the owner sends the pose of the
    /// ragdoll's bones (the pelvis in the world, every other bone relative to its parent) each network tick, and
    /// other machines just place their copy's bones there, smoothed. So everyone sees the same fall, and nothing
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
        [Header("Other players")]
        [Tooltip("How quickly other machines' copies follow the owner's pose (per second). Higher = tighter, but " +
                 "shows the network's 30 Hz steps.")]
        [SerializeField, Min(1f)] private float poseFollow = 20f;

        public struct RagdollState : INetworkSerializable, IEquatable<RagdollState>
        {
            public bool Down;
            public ushort Knockdowns;        // how many times the owner has gone down (wraps; only compared)
            public Vector3 PelvisPos;        // while down: world
            public Quaternion PelvisRot;
            public Quaternion[] BoneRots;    // while down: each ragdoll bone's local rotation (same order on every machine)

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref Down);
                serializer.SerializeValue(ref Knockdowns);
                if (!Down) return;
                serializer.SerializeValue(ref PelvisPos);
                serializer.SerializeValue(ref PelvisRot);

                int count = BoneRots?.Length ?? 0;
                serializer.SerializeValue(ref count);
                if (serializer.IsReader) BoneRots = new Quaternion[count];
                for (int i = 0; i < count; i++) serializer.SerializeValue(ref BoneRots[i]);
            }

            public bool Equals(RagdollState o)
            {
                if (Down != o.Down || Knockdowns != o.Knockdowns) return false;
                if (!Down) return true;
                if (PelvisPos != o.PelvisPos || PelvisRot != o.PelvisRot) return false;
                int n = BoneRots?.Length ?? 0;
                if (n != (o.BoneRots?.Length ?? 0)) return false;
                for (int i = 0; i < n; i++) if (BoneRots[i] != o.BoneRots[i]) return false;
                return true;
            }

            public override bool Equals(object obj) => obj is RagdollState o && Equals(o);
            public override int GetHashCode() => Down ? HashCode.Combine(Knockdowns, PelvisPos, PelvisRot) : Knockdowns.GetHashCode();
        }

        private readonly NetworkVariable<RagdollState> _state =
            new(writePerm: NetworkVariableWritePermission.Owner);

        // Every machine: the knockdown we're showing (owner: the latest one)
        private ushort _knockdowns;

        // Other machines
        private bool _warnedBoneCount;
        private int _missedKnockdowns;

        // ---- Owner ----

        /// <summary>Owner, every frame while down: send the pose as it's drawn.</summary>
        private void OwnerSyncPose(bool force = false)
        {
            var rots = new Quaternion[_bones.Length];
            for (int i = 0; i < _bones.Length; i++) rots[i] = _bones[i].localRotation;
            var next = new RagdollState { Down = true, Knockdowns = _knockdowns, PelvisPos = pelvis.position, PelvisRot = pelvis.rotation, BoneRots = rots };
            if (force || !next.Equals(_state.Value)) _state.Value = next;
        }

        /// <summary>Owner: up again.</summary>
        private void OwnerSetUp() => _state.Value = new RagdollState { Down = false, Knockdowns = _knockdowns };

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

        // Other machines: the pelvis pose we're showing, in the world. Kept here, not read back from the bone,
        // because the root (and so the bone) moves under it with the network every frame.
        private Vector3 _shownPelvisPos;
        private Quaternion _shownPelvisRot = Quaternion.identity;

        /// <summary>Other machines, on going down: start from the pose the body has now.</summary>
        private void RemoteStartPose()
        {
            _shownPelvisPos = pelvis.position;
            _shownPelvisRot = pelvis.rotation;
            ApplyPose(_state.Value, 1f);   // then straight onto the owner's pose
        }

        /// <summary>Other machines, every frame while down: move toward the owner's latest pose.</summary>
        private void RemoteFollowPose(float dt) => ApplyPose(_state.Value, 1f - Mathf.Exp(-poseFollow * dt));

        private void ApplyPose(in RagdollState state, float t)
        {
            if (!state.Down || state.BoneRots == null) return;
            if (state.BoneRots.Length != _bones.Length)
            {
                if (!_warnedBoneCount)
                {
                    _warnedBoneCount = true;
                    Debug.LogError($"[PlayerRagdoll] {name}: the owner's ragdoll has {state.BoneRots.Length} bones, this copy " +
                                   $"has {_bones.Length}. Same prefab on every machine? Only the pelvis follows.", this);
                }
            }
            else
            {
                for (int i = 1; i < _bones.Length; i++)   // 0 is the pelvis, placed below
                    _bones[i].localRotation = Quaternion.Slerp(_bones[i].localRotation, state.BoneRots[i], t);
            }
            _shownPelvisPos = Vector3.Lerp(_shownPelvisPos, state.PelvisPos, t);
            _shownPelvisRot = Quaternion.Slerp(_shownPelvisRot, state.PelvisRot, t);
            pelvis.SetPositionAndRotation(_shownPelvisPos, _shownPelvisRot);
        }
    }
}
