using System;
using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Vehicle values every machine needs for visuals, synced as ONE network variable.
    /// The server builds it during the physics step; modules read it in Present().
    /// Add fields here when a new module has something clients must see (e.g. engine RPM).
    /// </summary>
    public struct VehicleNetState : INetworkSerializable, IEquatable<VehicleNetState>
    {
        /// <summary>Front axle angle in degrees.</summary>
        public float SteerAngle;

        /// <summary>Brake amount 0..1.</summary>
        public float Brake;

        /// <summary>Brake lights on (VehicleLights decides: braking, reversing, slowing in a drift).</summary>
        public bool BrakeLights;

        /// <summary>The driver parked it (double-tap brake): the brake is held fully on until they drive off.</summary>
        public bool Parked;

        /// <summary>Headlights (and tail lights) on.</summary>
        public bool Headlights;

        /// <summary>How hard the gas is pressed, 0..1 (either direction). For the engine sound.</summary>
        public float Throttle;

        /// <summary>The engine is running (someone is driving). For the engine sound.</summary>
        public bool EngineOn;

        /// <summary>How hard the tyres are skidding, 0..1 (the worst wheel). For the skid sound.</summary>
        public float Skid;

        /// <summary>Lights smashed by damage: bit i = VehicleLights' light i (brake lights, then headlights, then tail lights).</summary>
        public uint BrokenLights;

        /// <summary>Forward speed (m/s), rounded to 0.1. For camera effects: clients' copies have no physics velocity.</summary>
        public float ForwardSpeed;

        /// <summary>Turn rate around the vehicle's up axis (degrees per second, + = right), rounded to 0.5. For camera effects.</summary>
        public float YawRate;

        /// <summary>Every wheel off the ground long enough for air control (VehicleHandling.Air). The driver's
        /// machine stops reversing camera steer while it's set; camera or audio can use it later.</summary>
        public bool Airborne;

        /// <summary>The nitro tank, 0 (empty) .. 1 (full), rounded to 0.01 (VehicleHandling.Boost). For the HUD.</summary>
        public float Nitro;

        /// <summary>A boost burst is adding its speed (Burst Time). For flames, sound, the camera.</summary>
        public bool Boosting;

        /// <summary>Counts up on every boost burst (wraps at 255). A change means "a burst just fired", even one
        /// chained onto another while Boosting stayed true: flames (VehicleBoostFx), the camera's burst punch.</summary>
        public byte Bursts;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref SteerAngle);
            serializer.SerializeValue(ref Brake);
            serializer.SerializeValue(ref BrakeLights);
            serializer.SerializeValue(ref Parked);
            serializer.SerializeValue(ref Headlights);
            serializer.SerializeValue(ref Throttle);
            serializer.SerializeValue(ref EngineOn);
            serializer.SerializeValue(ref Skid);
            serializer.SerializeValue(ref BrokenLights);
            serializer.SerializeValue(ref ForwardSpeed);
            serializer.SerializeValue(ref YawRate);
            serializer.SerializeValue(ref Airborne);
            serializer.SerializeValue(ref Nitro);
            serializer.SerializeValue(ref Boosting);
            serializer.SerializeValue(ref Bursts);
        }

        public bool Equals(VehicleNetState other) =>
            Mathf.Approximately(SteerAngle, other.SteerAngle) &&
            Mathf.Approximately(Brake, other.Brake) &&
            BrakeLights == other.BrakeLights &&
            Parked == other.Parked &&
            Headlights == other.Headlights &&
            Mathf.Approximately(Throttle, other.Throttle) &&
            EngineOn == other.EngineOn &&
            Mathf.Approximately(Skid, other.Skid) &&
            BrokenLights == other.BrokenLights &&
            Mathf.Approximately(ForwardSpeed, other.ForwardSpeed) &&
            Mathf.Approximately(YawRate, other.YawRate) &&
            Airborne == other.Airborne &&
            Mathf.Approximately(Nitro, other.Nitro) &&
            Boosting == other.Boosting &&
            Bursts == other.Bursts;

        public override bool Equals(object obj) => obj is VehicleNetState other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(HashCode.Combine(SteerAngle, Brake, BrakeLights, Headlights, Throttle, EngineOn, Skid), ForwardSpeed, YawRate, BrokenLights, Parked, Airborne, HashCode.Combine(Nitro, Boosting, Bursts));
    }
}
