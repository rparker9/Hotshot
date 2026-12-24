using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// Shows a jointed prop (FoodBody: a loose ragdoll) where the server has it. A NetworkTransform only moves one object;
    /// this sends the first Rigidbody's place (the hips) and how every other one is turned. The server simulates; the
    /// others ease onto the newest pose.
    ///
    /// Sent once per network tick while it moves, unreliably: about 70 bytes for 11 bodies. When it comes to rest, once
    /// more, reliably, then nothing. Anyone who joins asks for it once.
    ///
    /// Needs: every other Rigidbody under the first one, as the Ragdoll Wizard makes them. For a prop with a single
    /// Rigidbody use NetworkTransform + NetworkRigidbody instead.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PropPoseSync : NetBehaviour
    {
        private const float SnapDistance = 5f;   // m off where the server has it: jump there

        [Tooltip("How quickly the other machines ease onto the server's pose (per second). Higher = closer behind it, " +
                 "but shows the network's steps.")]
        [SerializeField, Min(1f)] private float followRate = 15f;

        private struct Pose : INetworkSerializable
        {
            public int Sequence;
            public Ride Ride;          // what the next two are measured from
            public Vector3 Position;   // the first body's
            public uint Rotation;      // the first body's, packed
            public uint[] Limbs;       // the others' local rotations, packed, in hierarchy order

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref Sequence);
                serializer.SerializeNetworkSerializable(ref Ride);
                if (Ride.OnBody) serializer.SerializeValue(ref Position);
                else NetPosition.Serialize(serializer, ref Position);
                serializer.SerializeValue(ref Rotation);
                int count = Limbs?.Length ?? 0;
                serializer.SerializeValue(ref count);
                if (serializer.IsReader) Limbs = new uint[Mathf.Clamp(count, 0, 64)];
                for (int i = 0; i < Limbs.Length; i++) serializer.SerializeValue(ref Limbs[i]);
            }
        }

        private Rigidbody[] _bodies = new Rigidbody[0];   // the first carries the rest; the same order on every machine
        private bool _ready;

        // Server
        private int _sequence, _lastTick = -1;
        private bool _restSent;
        private Rigidbody _on;       // pinned to this
        private float _onUntil;

        // The others
        private Pose _pose;
        private bool _hasPose, _placed, _warnedCount;

        private void Awake()
        {
            _bodies = GetComponentsInChildren<Rigidbody>(true);
            if (_bodies.Length < 2)
            {
                Debug.LogError($"[PropPoseSync] {name}: needs several jointed Rigidbodies, found {_bodies.Length}. For one, use " +
                               "NetworkTransform + NetworkRigidbody. Not synced.", this);
                return;
            }
            for (int i = 1; i < _bodies.Length; i++)
                if (!_bodies[i].transform.IsChildOf(_bodies[0].transform))
                {
                    Debug.LogError($"[PropPoseSync] {name}: '{_bodies[i].name}' isn't under '{_bodies[0].name}', so it can't be " +
                                   "shown in place. Parent it there. Not synced.", this);
                    return;
                }
            _ready = true;
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer || !_ready) return;
            foreach (Rigidbody body in _bodies)
            {
                body.isKinematic = true;
                body.interpolation = RigidbodyInterpolation.None;   // placed every frame, below
            }
            AskForPoseServerRpc();   // just spawned, or joined late
        }

        private void LateUpdate()
        {
            if (!_ready || !IsSpawned) return;
            if (IsServer) ServerSend();
            else Follow(Time.deltaTime);
        }

        // ============================================================
        // SERVER
        // ============================================================

        /// <summary>SERVER, every physics step it's held by a spear: what it's pinned to, if that moves.</summary>
        public void ServerRide(Rigidbody on)
        {
            _on = on;
            _onUntil = Time.time + 0.25f;
        }

        private void ServerSend()
        {
            int tick = NetworkManager.LocalTime.Tick;
            if (tick == _lastTick) return;
            _lastTick = tick;

            if (IsMoving())
            {
                _restSent = false;
                PoseClientsRpc(MakePose());
            }
            else if (!_restSent)
            {
                _restSent = true;
                RestTargetRpc(MakePose(), RpcTarget.NotServer);
            }
        }

        private bool IsMoving()
        {
            foreach (Rigidbody body in _bodies)
                if (!body.IsSleeping()) return true;
            return false;
        }

        private Pose MakePose()
        {
            var limbs = new uint[_bodies.Length - 1];
            for (int i = 0; i < limbs.Length; i++) limbs[i] = PackedRotation.Pack(_bodies[i + 1].transform.localRotation);
            Transform first = _bodies[0].transform;
            first.GetPositionAndRotation(out Vector3 at, out Quaternion turn);
            Ride ride = Ride.On(Time.time < _onUntil ? _on : null);
            ride.ToSent(ref at, ref turn);
            return new Pose { Sequence = ++_sequence, Ride = ride, Position = at, Rotation = PackedRotation.Pack(turn), Limbs = limbs };
        }

        [Rpc(SendTo.Server)]
        private void AskForPoseServerRpc(RpcParams rpcParams = default)
        {
            if (_ready) RestTargetRpc(MakePose(), RpcTarget.Single(rpcParams.Receive.SenderClientId, RpcTargetUse.Temp));
        }

        // ============================================================
        // THE OTHERS
        // ============================================================

        [Rpc(SendTo.NotServer, Delivery = RpcDelivery.Unreliable)]
        private void PoseClientsRpc(Pose pose) => Receive(pose);

        /// <summary>One that has to arrive: where it came to rest, or a newcomer's first.</summary>
        [Rpc(SendTo.SpecifiedInParams)]
        private void RestTargetRpc(Pose pose, RpcParams rpcParams) => Receive(pose);

        private void Receive(Pose pose)
        {
            if (!_ready || (_hasPose && pose.Sequence <= _pose.Sequence)) return;   // arrived late: there's a newer one
            if (pose.Limbs == null || pose.Limbs.Length != _bodies.Length - 1)
            {
                if (_warnedCount) return;
                _warnedCount = true;
                Debug.LogError($"[PropPoseSync] {name}: the server's has {pose.Limbs?.Length ?? 0} limbs, this copy has " +
                               $"{_bodies.Length - 1}. Same prefab on every machine? Pose ignored.", this);
                return;
            }
            _pose = pose;
            _hasPose = true;
        }

        private void Follow(float dt)
        {
            if (!_hasPose) return;
            Transform first = _bodies[0].transform;
            Vector3 at = _pose.Position;
            Quaternion turn = PackedRotation.Unpack(_pose.Rotation);
            if (!_pose.Ride.ToWorld(ref at, ref turn)) return;
            bool snap = !_placed || _pose.Ride.OnBody || Vector3.Distance(first.position, at) > SnapDistance;   // riding: easing would trail behind
            float t = snap ? 1f : 1f - Mathf.Exp(-followRate * dt);
            _placed = true;

            first.SetPositionAndRotation(Vector3.Lerp(first.position, at, t),
                                         Quaternion.Slerp(first.rotation, turn, t));
            for (int i = 0; i < _pose.Limbs.Length; i++)
            {
                Transform limb = _bodies[i + 1].transform;
                limb.localRotation = Quaternion.Slerp(limb.localRotation, PackedRotation.Unpack(_pose.Limbs[i]), t);
            }
        }
    }
}
