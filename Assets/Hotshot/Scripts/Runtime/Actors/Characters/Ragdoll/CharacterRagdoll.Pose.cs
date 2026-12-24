using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.World;

namespace Hotshot.Characters
{
    /// <summary>
    /// The pose stream while down, separate from the phase (which stays a small reliable NetworkVariable).
    ///
    /// Server: once per network tick, an unreliable message to every client (the owner too): the time it was taken
    /// (the server's own clock), which knockdown it belongs to, the pelvis in the world, and every other bone's local rotation
    /// packed into 4 bytes (smallest three). About 70 bytes a tick, against the ~200 a frame this used to send.
    ///
    /// Clients: snapshots go into a short buffer and are played back Pose Delay behind the newest one,
    /// interpolating between the two around the playback time, the way NetworkTransform does it. The playback
    /// clock runs on our own frame time and is only nudged toward "newest minus delay", so it never needs the two
    /// machines' clocks to agree, and a late or lost message just means holding the last pose a moment longer.
    /// </summary>
    public sealed partial class CharacterRagdoll
    {
        [Header("Clients: pose playback")]
        [Tooltip("How far (s) behind the server's newest pose clients show it. Enough to always have a pose " +
                 "on each side to interpolate between: about 3 network ticks.")]
        [Unit("s")][SerializeField, Min(0f)] private float poseDelay = 0.1f;

        public struct PoseSnapshot : INetworkSerializable
        {
            public double Time;          // the server's clock when taken
            public ushort Knockdowns;    // which knockdown it belongs to (older ones are ignored)
            public Ride Ride;            // what the pelvis is measured from: the world, or what it's pinned to
            public Vector3 PelvisPos;
            public uint PelvisRot;       // packed
            public uint[] Bones;         // packed local rotations, bone order (index 0, the pelvis, unused)

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref Time);
                serializer.SerializeValue(ref Knockdowns);
                serializer.SerializeNetworkSerializable(ref Ride);
                serializer.SerializeValue(ref PelvisPos);
                serializer.SerializeValue(ref PelvisRot);
                int count = Bones?.Length ?? 0;
                serializer.SerializeValue(ref count);
                if (serializer.IsReader) Bones = new uint[Mathf.Clamp(count, 0, 64)];
                for (int i = 0; i < Bones.Length; i++) serializer.SerializeValue(ref Bones[i]);
            }
        }

        // ============================================================
        // SERVER: SEND
        // ============================================================

        private int _lastSentTick = -1;
        private uint[] _sendBones;   // reused: the message is written out as soon as it's sent

        private bool _restSent;

        /// <summary>
        /// Server, every frame while limp: the pose, once per network tick. A dead body that has come to rest sends it once
        /// more, reliably, then nothing until something moves it.
        /// </summary>
        private void ServerSendLimpPose()
        {
            if (_phase == Phase.Dead && Asleep())
            {
                if (_restSent) return;
                _restSent = true;
                RestPoseTargetRpc(MakePose(), RpcTarget.NotServer);
                return;
            }
            _restSent = false;
            ServerSendPose();
        }

        private bool Asleep()
        {
            foreach (Rigidbody body in _phys)
                if (!body.IsSleeping()) return false;
            return true;
        }

        /// <summary>Server, every frame while down: send the pose as drawn, once per network tick (or now, if forced).</summary>
        private void ServerSendPose(bool force = false)
        {
            int tick = NetworkManager.LocalTime.Tick;
            if (!force && tick == _lastSentTick) return;
            _lastSentTick = tick;
            PoseRpc(MakePose());
        }

        private PoseSnapshot MakePose()
        {
            _sendBones ??= new uint[_bones.Length];   // written out as soon as it's sent, so it can be reused
            for (int i = 1; i < _bones.Length; i++) _sendBones[i] = PackedRotation.Pack(_bones[i].localRotation);
            pelvis.GetPositionAndRotation(out Vector3 at, out Quaternion turn);
            Ride ride = Ride.On(Time.time < _rideUntil ? _pinnedTo : null);   // CharacterRagdoll.Skewered.cs
            ride.ToSent(ref at, ref turn);
            return new PoseSnapshot
            {
                Time = NetworkManager.LocalTime.Time,
                Knockdowns = _knockdowns,
                Ride = ride,
                PelvisPos = at,
                PelvisRot = PackedRotation.Pack(turn),
                Bones = _sendBones,
            };
        }

        [Rpc(SendTo.NotServer, Delivery = RpcDelivery.Unreliable)]
        private void PoseRpc(PoseSnapshot snapshot) => ReceivePose(snapshot);

        /// <summary>One that has to arrive: where a dead body came to rest, or a newcomer's first look at one.</summary>
        [Rpc(SendTo.SpecifiedInParams)]
        private void RestPoseTargetRpc(PoseSnapshot snapshot, RpcParams rpcParams) => ReceivePose(snapshot);

        /// <summary>A client that has no pose of a limp body (it joined late) asks for one.</summary>
        [Rpc(SendTo.Server)]
        private void AskForPoseServerRpc(RpcParams rpcParams = default)
        {
            if (_ready && IsLimp)
                RestPoseTargetRpc(MakePose(), RpcTarget.Single(rpcParams.Receive.SenderClientId, RpcTargetUse.Temp));
        }

        // ============================================================
        // CLIENTS: BUFFER AND PLAY BACK
        // ============================================================

        private const int MaxBuffered = 16;
        private readonly List<PoseSnapshot> _poses = new();
        private double _playTime;
        private bool _playing;

        private void ReceivePose(in PoseSnapshot snapshot)
        {
            if (!_ready) return;
            if (snapshot.Bones == null || snapshot.Bones.Length != _bones.Length)
            {
                if (!_warnedBoneCount)
                {
                    _warnedBoneCount = true;
                    Debug.LogError($"[CharacterRagdoll] {name}: the server's ragdoll has {snapshot.Bones?.Length ?? 0} bones, " +
                                   $"this copy has {_bones.Length}. Same prefab on every machine? Pose ignored.", this);
                }
                return;
            }

            // From an older knockdown (a late straggler): no use. From a newer one: the old poses are no use.
            if (_poses.Count > 0 && _poses[^1].Knockdowns != snapshot.Knockdowns)
            {
                if (!IsNewer(snapshot.Knockdowns, _poses[^1].Knockdowns)) return;
                _poses.Clear();
                _playing = false;
            }

            // Unreliable: may arrive late or out of order. Keep them sorted; drop exact repeats.
            int at = _poses.Count;
            while (at > 0 && _poses[at - 1].Time > snapshot.Time) at--;
            if (at > 0 && _poses[at - 1].Time == snapshot.Time) return;
            _poses.Insert(at, snapshot);
            if (_poses.Count > MaxBuffered) _poses.RemoveAt(0);
        }

        /// <summary>Knockdown counters wrap; a is newer than b if it's at most half the range ahead.</summary>
        private static bool IsNewer(ushort a, ushort b) => (short)(a - b) > 0;

        /// <summary>Clients, on going down: show this knockdown's poses from the start.</summary>
        private void RemoteStartPose()
        {
            // Poses from an earlier knockdown are stale; this one's may already be here (they can beat the phase).
            _poses.RemoveAll(p => p.Knockdowns != _state.Value.Knockdowns);
            _playing = false;
            RemoteFollowPose(0f);
        }

        /// <summary>Clients, every frame while down: show the buffered pose at the playback time.</summary>
        private void RemoteFollowPose(float dt)
        {
            if (_poses.Count == 0) return;   // nothing yet (late joiner, or the first message lost): hold

            double newest = _poses[^1].Time;
            double target = newest - poseDelay;
            if (!_playing || System.Math.Abs(_playTime - target) > 0.5)
            {
                _playTime = target;   // start, or hopelessly off (a long stall): jump
                _playing = true;
            }
            else
            {
                _playTime += dt;
                _playTime += (target - _playTime) * Mathf.Clamp01(dt * 2f);   // drift gently toward the target
            }

            // The two snapshots around the playback time (or the newest, if we've caught up with it).
            int b = 0;
            while (b < _poses.Count && _poses[b].Time < _playTime) b++;
            if (b == 0) { ShowPose(_poses[0], _poses[0], 0f); return; }
            if (b == _poses.Count) { ShowPose(_poses[^1], _poses[^1], 0f); return; }
            PoseSnapshot from = _poses[b - 1], to = _poses[b];
            float t = (float)((_playTime - from.Time) / System.Math.Max(1e-6, to.Time - from.Time));
            ShowPose(from, to, t);

            // Older than the one we're leaving behind won't be needed again.
            if (b - 1 > 0) _poses.RemoveRange(0, b - 1);
        }

        private void ShowPose(in PoseSnapshot from, in PoseSnapshot to, float t)
        {
            for (int i = 1; i < _bones.Length; i++)   // 0 is the pelvis, placed below
                _bones[i].localRotation = Quaternion.Slerp(PackedRotation.Unpack(from.Bones[i]), PackedRotation.Unpack(to.Bones[i]), t);
            // Set in the world every frame: the root (and so the bone's parent) moves under it with the network.
            Vector3 a = from.PelvisPos, b = to.PelvisPos;
            Quaternion turnA = PackedRotation.Unpack(from.PelvisRot), turnB = PackedRotation.Unpack(to.PelvisRot);
            if (!from.Ride.ToWorld(ref a, ref turnA) || !to.Ride.ToWorld(ref b, ref turnB)) return;   // what it's pinned to isn't here
            pelvis.SetPositionAndRotation(Vector3.Lerp(a, b, t), Quaternion.Slerp(turnA, turnB, t));
        }

        /// <summary>For the readout: snapshots waiting, and how far behind the newest we're showing (s).</summary>
        private (int count, float behind) PoseBuffer() =>
            (_poses.Count, _poses.Count > 0 && _playing ? (float)(_poses[^1].Time - _playTime) : 0f);
    }
}
