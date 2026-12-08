using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Player
{
    /// <summary>
    /// The pose stream while down, separate from the phase (which stays a small reliable NetworkVariable).
    ///
    /// Owner: once per network tick, an unreliable message to everyone else: the time it was taken (the owner's
    /// own clock), which knockdown it belongs to, the pelvis in the world, and every other bone's local rotation
    /// packed into 4 bytes (smallest three). About 70 bytes a tick, against the ~200 a frame this used to send.
    ///
    /// Other machines: snapshots go into a short buffer and are played back Pose Delay behind the newest one,
    /// interpolating between the two around the playback time, the way NetworkTransform does it. The playback
    /// clock runs on our own frame time and is only nudged toward "newest minus delay", so it never needs the two
    /// machines' clocks to agree, and a late or lost message just means holding the last pose a moment longer.
    /// </summary>
    public sealed partial class PlayerRagdoll
    {
        [Header("Other players: pose playback")]
        [Tooltip("How far (s) behind the owner's newest pose other machines show it. Enough to always have a pose " +
                 "on each side to interpolate between: about 3 network ticks.")]
        [Unit("s")][SerializeField, Min(0f)] private float poseDelay = 0.1f;

        public struct PoseSnapshot : INetworkSerializable
        {
            public double Time;          // the owner's clock when taken
            public ushort Knockdowns;    // which knockdown it belongs to (older ones are ignored)
            public Vector3 PelvisPos;    // world
            public uint PelvisRot;       // packed
            public uint[] Bones;         // packed local rotations, bone order (index 0, the pelvis, unused)

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref Time);
                serializer.SerializeValue(ref Knockdowns);
                serializer.SerializeValue(ref PelvisPos);
                serializer.SerializeValue(ref PelvisRot);
                int count = Bones?.Length ?? 0;
                serializer.SerializeValue(ref count);
                if (serializer.IsReader) Bones = new uint[Mathf.Clamp(count, 0, 64)];
                for (int i = 0; i < Bones.Length; i++) serializer.SerializeValue(ref Bones[i]);
            }
        }

        // ============================================================
        // OWNER: SEND
        // ============================================================

        private int _lastSentTick = -1;
        private uint[] _sendBones;   // reused: the message is written out as soon as it's sent

        /// <summary>Owner, every frame while down: send the pose as drawn, once per network tick (or now, if forced).</summary>
        private void OwnerSendPose(bool force = false)
        {
            int tick = NetworkManager.LocalTime.Tick;
            if (!force && tick == _lastSentTick) return;
            _lastSentTick = tick;

            _sendBones ??= new uint[_bones.Length];
            for (int i = 1; i < _bones.Length; i++) _sendBones[i] = PackRotation(_bones[i].localRotation);
            PoseRpc(new PoseSnapshot
            {
                Time = NetworkManager.LocalTime.Time,
                Knockdowns = _knockdowns,
                PelvisPos = pelvis.position,
                PelvisRot = PackRotation(pelvis.rotation),
                Bones = _sendBones,
            });
        }

        [Rpc(SendTo.NotOwner, Delivery = RpcDelivery.Unreliable)]
        private void PoseRpc(PoseSnapshot snapshot, RpcParams rpcParams = default)
        {
            if (IsServer && rpcParams.Receive.SenderClientId != OwnerClientId) return;   // only the owner's pose
            ReceivePose(snapshot);
        }

        // ============================================================
        // OTHER MACHINES: BUFFER AND PLAY BACK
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
                    Debug.LogError($"[PlayerRagdoll] {name}: the owner's ragdoll has {snapshot.Bones?.Length ?? 0} bones, " +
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

        /// <summary>Other machines, on going down: show this knockdown's poses from the start.</summary>
        private void RemoteStartPose()
        {
            // Poses from an earlier knockdown are stale; this one's may already be here (they can beat the phase).
            _poses.RemoveAll(p => p.Knockdowns != _state.Value.Knockdowns);
            _playing = false;
            RemoteFollowPose(0f);
        }

        /// <summary>Other machines, every frame while down: show the buffered pose at the playback time.</summary>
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
                _bones[i].localRotation = Quaternion.Slerp(UnpackRotation(from.Bones[i]), UnpackRotation(to.Bones[i]), t);
            // Set in the world every frame: the root (and so the bone's parent) moves under it with the network.
            pelvis.SetPositionAndRotation(Vector3.Lerp(from.PelvisPos, to.PelvisPos, t),
                                          Quaternion.Slerp(UnpackRotation(from.PelvisRot), UnpackRotation(to.PelvisRot), t));
        }

        /// <summary>For the readout: snapshots waiting, and how far behind the newest we're showing (s).</summary>
        private (int count, float behind) PoseBuffer() =>
            (_poses.Count, _poses.Count > 0 && _playing ? (float)(_poses[^1].Time - _playTime) : 0f);

        // ============================================================
        // ROTATIONS IN 4 BYTES ("smallest three")
        // ============================================================
        // A unit quaternion's largest component can be rebuilt from the other three, which all lie within
        // ±1/√2. So: 2 bits for which one was dropped, 10 bits for each of the others. About 0.1° of error.

        private const float QMin = -0.70710678f, QRange = 1.41421356f, QSteps = 1023f;

        private static uint PackRotation(Quaternion q)
        {
            q.Normalize();
            float ax = Mathf.Abs(q.x), ay = Mathf.Abs(q.y), az = Mathf.Abs(q.z), aw = Mathf.Abs(q.w);
            uint index = 0; float largest = ax, sign = q.x;
            if (ay > largest) { index = 1; largest = ay; sign = q.y; }
            if (az > largest) { index = 2; largest = az; sign = q.z; }
            if (aw > largest) { index = 3; sign = q.w; }
            if (sign < 0f) { q.x = -q.x; q.y = -q.y; q.z = -q.z; q.w = -q.w; }   // q and -q are the same turn

            float a, b, c;
            switch (index)
            {
                case 0: a = q.y; b = q.z; c = q.w; break;
                case 1: a = q.x; b = q.z; c = q.w; break;
                case 2: a = q.x; b = q.y; c = q.w; break;
                default: a = q.x; b = q.y; c = q.z; break;
            }
            return (index << 30) | (Quantize(a) << 20) | (Quantize(b) << 10) | Quantize(c);
        }

        private static Quaternion UnpackRotation(uint packed)
        {
            uint index = packed >> 30;
            float a = Dequantize((packed >> 20) & 1023u);
            float b = Dequantize((packed >> 10) & 1023u);
            float c = Dequantize(packed & 1023u);
            float d = Mathf.Sqrt(Mathf.Max(0f, 1f - a * a - b * b - c * c));
            return index switch
            {
                0 => new Quaternion(d, a, b, c),
                1 => new Quaternion(a, d, b, c),
                2 => new Quaternion(a, b, d, c),
                _ => new Quaternion(a, b, c, d),
            };
        }

        private static uint Quantize(float v) => (uint)Mathf.Clamp(Mathf.RoundToInt((v - QMin) / QRange * QSteps), 0, 1023);
        private static float Dequantize(uint v) => v / QSteps * QRange + QMin;
    }
}
