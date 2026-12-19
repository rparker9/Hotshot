using System;
using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// One dent in the body, in the vehicle root's local space. The server writes these into VehicleDamage.Dents;
    /// every machine rebuilds the mesh (VehicleDamage.Dents.cs) from the whole list, so the shape is the same everywhere.
    /// </summary>
    public struct VehicleDent : INetworkSerializable, IEquatable<VehicleDent>
    {
        /// <summary>Centre of the dent (root-local, m, on the body before the nose folded).</summary>
        public Vector3 Point;

        /// <summary>From the centre to either end (root-local, m): a wall dents the whole bumper. Zero = a round dent.</summary>
        public Vector3 HalfLength;

        /// <summary>Which way the metal is pushed (root-local, unit length): into the body.</summary>
        public Vector3 Direction;

        /// <summary>How far the dent reaches past its flat middle (m).</summary>
        public float Radius;

        /// <summary>Half the width of its flat middle (m): what the surface pressed on. Zero = deepest along a line.</summary>
        public float HalfWidth;

        /// <summary>How far the centre is pushed in (m).</summary>
        public float Depth;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Point);
            serializer.SerializeValue(ref HalfLength);
            serializer.SerializeValue(ref Direction);
            serializer.SerializeValue(ref Radius);
            serializer.SerializeValue(ref HalfWidth);
            serializer.SerializeValue(ref Depth);
        }

        public bool Equals(VehicleDent other) =>
            Point == other.Point && HalfLength == other.HalfLength && Direction == other.Direction && Radius == other.Radius
            && HalfWidth == other.HalfWidth && Depth == other.Depth;

        public override bool Equals(object obj) => obj is VehicleDent other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Point, HalfLength, Direction, Radius, HalfWidth, Depth);
    }

    /// <summary>The four parts of the body that take damage separately. Front is the vehicle's +Z.</summary>
    public enum VehicleZone
    {
        Front = 0,
        Rear = 1,
        Left = 2,
        Right = 3,
    }
}
