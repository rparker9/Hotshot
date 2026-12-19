using System;
using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// One bullet hit on the body, in the vehicle root's local space. The server writes these into
    /// VehicleDamage.Holes; every machine passes them (VehicleDamage.Holes.cs) to the body and glass shaders.
    /// </summary>
    public struct VehicleHole : INetworkSerializable, IEquatable<VehicleHole>
    {
        /// <summary>Where the shot hit (root-local, m, on the body before the nose folded).</summary>
        public Vector3 Point;

        /// <summary>Which way the shot was travelling (root-local, unit length). Shaders mark along it.</summary>
        public Vector3 Direction;

        /// <summary>Width of the hole's mark (m).</summary>
        public float Size;

        /// <summary>Counts up with every hole the vehicle takes: higher = newer. The server replaces the oldest.</summary>
        public uint Serial;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Point);
            serializer.SerializeValue(ref Direction);
            serializer.SerializeValue(ref Size);
            serializer.SerializeValue(ref Serial);
        }

        public bool Equals(VehicleHole other) =>
            Point == other.Point && Direction == other.Direction && Size == other.Size && Serial == other.Serial;

        public override bool Equals(object obj) => obj is VehicleHole other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Point, Direction, Size, Serial);
    }
}
