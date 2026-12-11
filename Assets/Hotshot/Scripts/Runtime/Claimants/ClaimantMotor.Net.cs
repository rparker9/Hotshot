using System;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Characters;

namespace Hotshot.Claimants
{
    /// <summary>
    /// The network side of ClaimantMotor. The server simulates the body; everything else is synced:
    ///   - its decisions: situation, goal, how it got into the air, how fast it can run, who it's after, each arm's job;
    ///   - its body, about 20 times a second, measured from the vehicle while it's on or near it (so each machine places
    ///     it against its own copy of the vehicle and it never trails the truck you see), or from the world once it's
    ///     away from it. The others ease toward it, carried on by its velocity between updates.
    /// Hands aren't synced: every machine works out its own holds on its own copy of the vehicle (ClaimantHolds).
    /// ClaimantMotor.cs is the movement.
    /// </summary>
    public sealed partial class ClaimantMotor
    {
        private const float PoseInterval = 0.05f;    // s between body updates
        private const float NearVehicle = 30f;       // m: measured from the vehicle within this
        private const float SnapDistance = 5f;       // m off where the server has it: jump there instead of easing
        private const float FollowRate = 12f;        // per second: how quickly the others ease onto the server's body
        private const float MostExtrapolation = 0.25f;   // s: an update older than this isn't carried any further

        /// <summary>Where the server has its body.</summary>
        private struct BodyPose : INetworkSerializable
        {
            public int Sequence;
            public bool OnVehicle;     // in the vehicle's space (and its velocity relative to it), or the world's
            public Vector3 Position;
            public Vector3 Velocity;

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref Sequence);
                serializer.SerializeValue(ref OnVehicle);
                serializer.SerializeValue(ref Position);
                serializer.SerializeValue(ref Velocity);
            }
        }

        private readonly NetworkVariable<ClaimantSituation> _netSituation = new(ClaimantSituation.Ground);
        private readonly NetworkVariable<ClaimantGoal> _netGoal = new();
        private readonly NetworkVariable<ClaimantFlight> _netFlight = new();
        private readonly NetworkVariable<uint> _netJobs = new(0u);
        private readonly NetworkVariable<float> _netSpeed = new(0f);
        private readonly NetworkVariable<NetworkObjectReference> _netPrey = new();

        private float _nextPose;
        private int _poseSequence;
        private BodyPose _pose;
        private float _poseTime;
        private bool _hasPose;

        public override void OnNetworkSpawn()
        {
            if (TryGetComponent(out ClaimantMind mind)) mind.enabled = IsServer;   // only the server decides
            else Debug.LogError($"[ClaimantMotor] {name}: no ClaimantMind, so it will only ever run.", this);

            if (IsServer) _netGoal.Value = Goal.Rounded();
            Goal = _netGoal.Value;
            Flight = _netFlight.Value;
            Begin(_netSituation.Value);   // joined late: start in whatever it's doing
        }

        public override void OnNetworkDespawn()
        {
            if (TryGetComponent(out ClaimantMind mind)) mind.enabled = false;
        }

        /// <summary>SERVER: go after this person. Null: back to the cargo.</summary>
        public void ServerSetPrey(CharacterRoot prey)
        {
            if (!RequireServer() || prey == Prey) return;
            Prey = prey;
            _netPrey.Value = prey != null ? new NetworkObjectReference(prey.NetworkObject) : default;
        }

        /// <summary>
        /// Change situation. Only the server's counts; the others follow it (NetTick).
        /// </summary>
        private void Decide(ClaimantSituation next)
        {
            if (!IsServer) return;
            _netSituation.Value = next;
            Enter(next);
        }

        /// <summary>Into the air, like this. Like Decide, only the server's counts.</summary>
        private void Launch(ClaimantFlight flight)
        {
            if (!IsServer) return;
            Flight = _netFlight.Value = flight;
            Decide(ClaimantSituation.Air);
        }

        /// <summary>Every frame. Server: publish its decisions and its body. Others: catch up with the server.</summary>
        private void NetTick()
        {
            if (IsServer)
            {
                // Only sent when they change.
                _netGoal.Value = Goal.Rounded();
                _netJobs.Value = Jobs.Bits;
                _netSpeed.Value = Mathf.Round(Speed * 2f) / 2f;

                if (Time.time >= _nextPose)
                {
                    _nextPose = Time.time + PoseInterval;
                    PoseRpc(MakePose());
                }
                return;
            }
            Goal = _netGoal.Value;       // before the situation: a leap needs to know where it lands...
            Flight = _netFlight.Value;   // ...and what kind of flight it is
            Prey = _netPrey.Value.TryGet(out NetworkObject prey) ? prey.GetComponent<CharacterRoot>() : null;
            if (Situation != _netSituation.Value) Enter(_netSituation.Value);
            Jobs = new ClaimantJobs { Bits = _netJobs.Value };
            Speed = _netSpeed.Value;
        }

        /// <summary>SERVER: where the body is, from the vehicle while it's on or near it, else from the world.</summary>
        private BodyPose MakePose()
        {
            Vector3 position = _rb.position, velocity = _rb.linearVelocity;
            bool onVehicle = IsHolding || (Situation != ClaimantSituation.Dead && Goal.Kind != GoalKind.Den &&
                                           Vector3.Distance(position, Vehicle.position) < NearVehicle);
            if (onVehicle)
            {
                Vector3 ride = _vehicleBody != null ? _vehicleBody.GetPointVelocity(position) : _vehicleVelocity;
                position = Vehicle.InverseTransformPoint(position);
                velocity = Vehicle.InverseTransformDirection(velocity - ride);
            }
            return new BodyPose { Sequence = ++_poseSequence, OnVehicle = onVehicle, Position = position, Velocity = velocity };
        }

        [Rpc(SendTo.NotServer, Delivery = RpcDelivery.Unreliable)]
        private void PoseRpc(BodyPose pose)
        {
            if (_hasPose && pose.Sequence <= _pose.Sequence) return;   // arrived late: there's a newer one
            _pose = pose;
            _poseTime = Time.time;
            _hasPose = true;
        }

        /// <summary>
        /// Others: ease onto the server's body, carried on by its velocity since the last update. Measured from the
        /// vehicle, it's placed against this machine's own copy of it. Too far out to ease (joined late): jump there.
        /// </summary>
        private void Follow(float dt)
        {
            if (!_hasPose) return;
            float age = Mathf.Min(Time.time - _poseTime, MostExtrapolation);

            Vector3 target, velocity;
            if (_pose.OnVehicle)
            {
                target = Vehicle.TransformPoint(_pose.Position + _pose.Velocity * age);
                velocity = Vehicle.TransformDirection(_pose.Velocity) + _rideVelocity;
            }
            else
            {
                target = _pose.Position + _pose.Velocity * age;
                velocity = _pose.Velocity;
            }

            Vector3 position = transform.position;
            position = Vector3.Distance(position, target) > SnapDistance
                ? target
                : Vector3.Lerp(position, target, 1f - Mathf.Exp(-FollowRate * dt));
            transform.position = position;
            Velocity = velocity;
        }
    }
}
