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
    /// Getting up, the owner teleports (not interpolates) its NetworkTransform to the get-up point and sends it;
    /// other machines put the root there before blending into the animation, and hold it until the blend is done,
    /// so the body doesn't snap back to where it fell and then slide across.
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
            public Vector3 GetUpPos;         // once up again: where the root was put (world)

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref Down);
                serializer.SerializeValue(ref Knockdowns);
                if (!Down)
                {
                    serializer.SerializeValue(ref GetUpPos);
                    return;
                }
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
                if (!Down) return GetUpPos == o.GetUpPos;
                if (PelvisPos != o.PelvisPos || PelvisRot != o.PelvisRot) return false;
                int n = BoneRots?.Length ?? 0;
                if (n != (o.BoneRots?.Length ?? 0)) return false;
                for (int i = 0; i < n; i++) if (BoneRots[i] != o.BoneRots[i]) return false;
                return true;
            }

            public override bool Equals(object obj) => obj is RagdollState o && Equals(o);
            public override int GetHashCode() => Down ? HashCode.Combine(PelvisPos, PelvisRot) : GetUpPos.GetHashCode();
        }

        private readonly NetworkVariable<RagdollState> _state =
            new(writePerm: NetworkVariableWritePermission.Owner);

        [Tooltip("Other machines: the network's root counts as caught up with the get-up spot within this distance (m).")]
        [SerializeField] private float arriveDistance = 0.3f;
        [Tooltip("Other machines: after the get-up blend, keep holding the root at most this long (s) for the network to catch up.")]
        [SerializeField] private float maxHoldWait = 1f;

        // Every machine: the knockdown we're showing (owner: the latest one)
        private ushort _knockdowns;

        // Other machines
        private Vector3 _heldRoot;
        private bool _holdingRoot;
        private float _holdTime;
        private bool _warnedBoneCount;
        private int _missedKnockdowns;

        // ---- Owner ----

        /// <summary>Owner, every frame while down: send the pose as it's drawn.</summary>
        private void OwnerSyncPose(bool force = false)
        {
            var rots = new Quaternion[_bodies.Length];
            for (int i = 0; i < _bodies.Length; i++) rots[i] = _bodies[i].transform.localRotation;
            var next = new RagdollState { Down = true, Knockdowns = _knockdowns, PelvisPos = pelvis.position, PelvisRot = pelvis.rotation, BoneRots = rots };
            if (force || !next.Equals(_state.Value)) _state.Value = next;
        }

        /// <summary>Owner: up again at this root position. Teleports the NetworkTransform so others snap, not slide.</summary>
        private void OwnerSetUp(Vector3 getUpPos)
        {
            if (TryGetComponent(out NetworkTransform netTransform) && netTransform.IsSpawned)
                netTransform.Teleport(getUpPos, transform.rotation, transform.localScale);
            _state.Value = new RagdollState { Down = false, Knockdowns = _knockdowns, GetUpPos = getUpPos };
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

        /// <summary>Other machines, every frame while down: move toward the owner's latest pose.</summary>
        private void RemoteFollowPose(float dt) => ApplyPose(_state.Value, 1f - Mathf.Exp(-poseFollow * dt));

        private void ApplyPose(in RagdollState state, float t)
        {
            if (!state.Down || state.BoneRots == null) return;
            if (state.BoneRots.Length != _bodies.Length)
            {
                if (!_warnedBoneCount)
                {
                    _warnedBoneCount = true;
                    Debug.LogError($"[PlayerRagdoll] {name}: the owner's ragdoll has {state.BoneRots.Length} bones, this copy " +
                                   $"has {_bodies.Length}. Same prefab on every machine? Only the pelvis follows.", this);
                }
            }
            else
            {
                for (int i = 0; i < _bodies.Length; i++)
                {
                    Transform bone = _bodies[i].transform;
                    if (bone == pelvis) continue;
                    bone.localRotation = Quaternion.Slerp(bone.localRotation, state.BoneRots[i], t);
                }
            }
            pelvis.SetPositionAndRotation(Vector3.Lerp(pelvis.position, state.PelvisPos, t),
                                          Quaternion.Slerp(pelvis.rotation, state.PelvisRot, t));
        }

        /// <summary>Other machines: take the root over from the NetworkTransform and keep it here.</summary>
        private void HoldRoot(Vector3 position)
        {
            _heldRoot = position;
            _holdingRoot = true;
            _holdTime = 0f;
            transform.position = position;
        }

        /// <summary>
        /// Other machines, every frame (PlayerRoot's LateTick): keep the root where we put it, so the animated pose
        /// the blend pulls toward is at the get-up spot.
        /// </summary>
        private void RemoteHoldRoot()
        {
            if (!_holdingRoot) return;
            // Where the NetworkTransform (or nothing) left the root since our last write. Equal to ours means
            // nobody moved it, which is just as safe to let go of.
            bool netAtSpot = (transform.position - _heldRoot).sqrMagnitude < arriveDistance * arriveDistance;
            transform.position = _heldRoot;

            // Let go once the blend is done AND the NetworkTransform has the get-up spot too (the owner's teleport
            // arrived). Letting go earlier hands the root back to a stale position: the body slides away.
            if (_phase != Phase.Up) return;
            _holdTime += Time.deltaTime;
            if (netAtSpot) _holdingRoot = false;
            else if (_holdTime > maxHoldWait)
            {
                _holdingRoot = false;
                Debug.LogWarning($"[PlayerRagdoll] {name}: the NetworkTransform never reached the get-up spot " +
                                 $"({maxHoldWait}s after the blend). Did the owner's Teleport reach us? Letting go anyway.", this);
            }
        }

        /// <summary>
        /// Other machines, last thing before rendering: hold the root again. Whatever moved it after our LateTick
        /// (the NetworkTransform, if it applies after LateUpdate) is undone, and the bones move back with it.
        /// </summary>
        private void OnBeforeRender(UnityEngine.Rendering.ScriptableRenderContext context, System.Collections.Generic.List<Camera> cameras)
        {
            if (!_holdingRoot || this == null) return;
            transform.position = _heldRoot;
        }
    }
}
