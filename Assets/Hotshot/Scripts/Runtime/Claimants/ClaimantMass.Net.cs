using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// The network side of ClaimantMass. The server simulates it; everything the others need is sent:
    ///   - its knot, about 20 times a second (unreliable), measured from the vehicle it's after while it's holding it or
    ///     within 30 m of it, else from the world. Each machine places it against its own copy of the vehicle, so it
    ///     never trails the truck you see; between updates it's carried on by its velocity and eased in.
    ///   - each tentacle's hold whenever it changes (reliable): free, reaching (and how long the strike takes) or holding,
    ///     and where: a collider on a networked object (by its index in that object's colliders) and a point on it,
    ///     or a fixed world point for anything else (the ground). Joining late, it asks for all of them once.
    ///   - whether it's stunned (a NetworkVariable), so it's drawn limp.
    /// The others never choose holds or pull: they only draw what the server says.
    /// </summary>
    public sealed partial class ClaimantMass
    {
        private const float PoseInterval = 0.05f;        // s between knot updates
        private const float NearVehicle = 30f;           // m: measured from the vehicle within this
        private const float SnapDistance = 5f;           // m off where the server has it: jump there
        private const float FollowRate = 12f;            // per second: how quickly the others ease onto it
        private const float MostExtrapolation = 0.25f;   // s: an update older than this isn't carried further

        /// <summary>One tentacle's hold, as sent.</summary>
        private struct NetHold : INetworkSerializable, System.IEquatable<NetHold>
        {
            public byte State;                    // ClaimantTentacle.State
            public bool World;                    // a fixed world point (Point, Normal in world space)
            public NetworkObjectReference Object; // else: on this networked object...
            public ushort Collider;               // ...this collider of it (index in GetComponentsInChildren)...
            public Vector3 Point, Normal;         // ...at this point (the collider's space)
            public bool Nailed;                   // a spear holds it there
            public float Duration;                // reaching: how long the strike takes

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref State);
                if (State == (byte)ClaimantTentacle.State.Free) return;
                serializer.SerializeValue(ref Nailed);
                serializer.SerializeValue(ref World);
                if (!World)
                {
                    serializer.SerializeValue(ref Object);
                    serializer.SerializeValue(ref Collider);
                }
                serializer.SerializeValue(ref Point);
                serializer.SerializeValue(ref Normal);
                serializer.SerializeValue(ref Duration);
            }

            public bool Equals(NetHold o) =>
                State == o.State && World == o.World && Object.Equals(o.Object) && Collider == o.Collider && Point == o.Point && Nailed == o.Nailed;
        }

        /// <summary>Where the server has the knot.</summary>
        private struct NetPose : INetworkSerializable
        {
            public int Sequence;
            public bool OnVehicle;     // in the vehicle's space (and its velocity relative to it), or the world's
            public Vector3 Position, Velocity;

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref Sequence);
                serializer.SerializeValue(ref OnVehicle);
                serializer.SerializeValue(ref Position);
                serializer.SerializeValue(ref Velocity);
            }
        }

        private readonly NetworkVariable<NetworkObjectReference> _netVehicle = new();
        private readonly NetworkVariable<bool> _netStunned = new(false);   // the others draw it limp
        private readonly Dictionary<NetworkObject, Collider[]> _colliders = new();
        private NetHold[] _sent = new NetHold[0];
        private float _nextPose;
        private int _poseSequence;
        private NetPose _pose;
        private float _poseTime;
        private bool _hasPose;

        public override void OnNetworkSpawn()
        {
            Build();
            if (IsServer) PublishVehicle();
            else AskForHoldsRpc();   // joined late, or just spawned: everything the server has
        }

        public override void OnNetworkDespawn() => _colliders.Clear();

        /// <summary>SERVER: tell the others which vehicle the knot is measured from.</summary>
        private void PublishVehicle()
        {
            NetworkObject on = _vehicle != null ? _vehicle.GetComponentInParent<NetworkObject>() : null;
            if (_vehicle != null && on == null)
                Debug.LogError($"[ClaimantMass] {name}: the vehicle '{_vehicle.name}' isn't a NetworkObject, so the others " +
                               "will see it trailing behind the truck.", this);
            _netVehicle.Value = on != null ? new NetworkObjectReference(on) : default;
        }

        /// <summary>The vehicle the knot is measured from, on this machine.</summary>
        private Transform PoseVehicle =>
            IsServer ? (_vehicle != null ? _vehicle.transform : null)
                     : _netVehicle.Value.TryGet(out NetworkObject on) ? on.transform : null;

        private void Update()
        {
            if (!_built || !IsSpawned) return;
            if (!IsServer)
            {
                Follow(Mathf.Min(Time.deltaTime, 0.05f));
                return;
            }
            if (Time.time < _nextPose) return;
            _nextPose = Time.time + PoseInterval;
            PoseRpc(MakePose());
        }

        // ============================================================
        // THE KNOT
        // ============================================================

        private NetPose MakePose()
        {
            Vector3 position = _rb.position, velocity = _rb.linearVelocity;
            Transform vehicle = PoseVehicle;
            bool onVehicle = vehicle != null && (HoldingVehicle > 0 || Vector3.Distance(position, vehicle.position) < NearVehicle);
            if (onVehicle)
            {
                velocity = vehicle.InverseTransformDirection(velocity - VehicleVelocity(position));
                position = vehicle.InverseTransformPoint(position);
            }
            return new NetPose { Sequence = ++_poseSequence, OnVehicle = onVehicle, Position = position, Velocity = velocity };
        }

        [Rpc(SendTo.NotServer, Delivery = RpcDelivery.Unreliable)]
        private void PoseRpc(NetPose pose)
        {
            if (_hasPose && pose.Sequence <= _pose.Sequence) return;   // arrived late: there's a newer one
            _pose = pose;
            _poseTime = Time.time;
            _hasPose = true;
        }

        /// <summary>The others: ease onto the server's knot, carried on by its velocity since the last update.</summary>
        private void Follow(float dt)
        {
            if (!_hasPose) return;
            float age = Mathf.Min(Time.time - _poseTime, MostExtrapolation);
            Transform vehicle = PoseVehicle;
            Vector3 target = _pose.OnVehicle && vehicle != null
                ? vehicle.TransformPoint(_pose.Position + _pose.Velocity * age)
                : _pose.Position + _pose.Velocity * age;
            Vector3 position = transform.position;
            transform.position = Vector3.Distance(position, target) > SnapDistance
                ? target
                : Vector3.Lerp(position, target, 1f - Mathf.Exp(-FollowRate * dt));
        }

        // ============================================================
        // THE HOLDS
        // ============================================================

        /// <summary>SERVER, every physics step: send every tentacle whose hold changed.</summary>
        private void SendHolds()
        {
            for (int i = 0; i < _tentacles.Length; i++)
            {
                NetHold hold = Describe(_tentacles[i]);
                if (hold.Equals(_sent[i])) continue;
                _sent[i] = hold;
                HoldRpc((byte)i, hold, RpcTarget.NotServer);
            }
        }

        [Rpc(SendTo.Server)]
        private void AskForHoldsRpc(RpcParams rpcParams = default)
        {
            if (!_built) return;
            ulong asker = rpcParams.Receive.SenderClientId;
            for (int i = 0; i < _tentacles.Length; i++)
                HoldRpc((byte)i, Describe(_tentacles[i]), RpcTarget.Single(asker, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.SpecifiedInParams)]
        private void HoldRpc(byte index, NetHold hold, RpcParams rpcParams)
        {
            if (!_built || index >= _tentacles.Length) return;
            Apply(_tentacles[index], hold);
        }

        /// <summary>SERVER: a tentacle's hold, in words every machine understands.</summary>
        private NetHold Describe(ClaimantTentacle tentacle)
        {
            var hold = new NetHold { State = (byte)tentacle.Now };
            if (tentacle.Now == ClaimantTentacle.State.Free || !tentacle.HoldIsThere) return new NetHold();
            hold.Duration = tentacle.Duration;
            hold.Nailed = tentacle.Nailed;

            NetworkObject on = tentacle.World || tentacle.Collider == null ? null : tentacle.Collider.GetComponentInParent<NetworkObject>();
            int index = on != null && on.IsSpawned ? System.Array.IndexOf(CollidersOf(on), tentacle.Collider) : -1;
            if (index >= 0)
            {
                hold.Object = new NetworkObjectReference(on);
                hold.Collider = (ushort)index;
                hold.Point = tentacle.Local;
                hold.Normal = tentacle.LocalNormal;
            }
            else
            {
                // The ground and anything else that isn't networked: it's in the same place on every machine.
                hold.World = true;
                hold.Point = tentacle.Hold;
                hold.Normal = tentacle.HoldNormal;
            }
            return hold;
        }

        /// <summary>The others: take the server's word for a tentacle's hold.</summary>
        private void Apply(ClaimantTentacle tentacle, NetHold hold)
        {
            var state = (ClaimantTentacle.State)hold.State;
            tentacle.Nailed = state != ClaimantTentacle.State.Free && hold.Nailed;
            if (state == ClaimantTentacle.State.Free)
            {
                tentacle.LetGo(0f);
                return;
            }

            if (hold.World)
            {
                tentacle.World = true;
                tentacle.Collider = null;
            }
            else
            {
                Collider[] colliders = hold.Object.TryGet(out NetworkObject on) ? CollidersOf(on) : null;
                if (colliders == null || hold.Collider >= colliders.Length)
                {
                    Debug.LogWarning($"[ClaimantMass] {name}: a tentacle holds something this machine can't find " +
                                     "(a collider index that doesn't match). Drawn as free.", this);
                    tentacle.LetGo(0f);
                    return;
                }
                tentacle.World = false;
                tentacle.Collider = colliders[hold.Collider];
            }
            tentacle.Local = hold.Point;
            tentacle.LocalNormal = hold.Normal;

            if (state == ClaimantTentacle.State.Reaching && tentacle.Now != ClaimantTentacle.State.Reaching)
            {
                tentacle.From = tentacle.Tip - transform.position;
                tentacle.Start = Time.time;
                tentacle.Duration = Mathf.Max(0.05f, hold.Duration);
            }
            tentacle.Now = state;
        }

        /// <summary>A networked object's colliders, in an order every machine agrees on (its hierarchy).</summary>
        private Collider[] CollidersOf(NetworkObject on)
        {
            if (!_colliders.TryGetValue(on, out Collider[] colliders))
                _colliders[on] = colliders = on.GetComponentsInChildren<Collider>(true);
            return colliders;
        }
    }
}
