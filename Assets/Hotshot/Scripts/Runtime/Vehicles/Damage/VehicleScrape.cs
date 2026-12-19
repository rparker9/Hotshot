using System;
using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// One scraped patch of the body, in the vehicle root's local space. The server writes these into
    /// VehicleDamage.Scrapes; every machine passes them (VehicleDamage.Scrapes.cs) to the body shader, which scratches
    /// the paint there.
    /// </summary>
    public struct VehicleScrape : INetworkSerializable, IEquatable<VehicleScrape>
    {
        /// <summary>Middle of the patch (root-local, m, on the body before the nose folded).</summary>
        public Vector3 Point;

        /// <summary>From the middle to either end (root-local, m). Zero = a round patch.</summary>
        public Vector3 HalfLength;

        /// <summary>Into the body (root-local, unit length): only the side facing the ground or wall is scratched.</summary>
        public Vector3 Normal;

        /// <summary>Which way it slid (root-local, unit length): the scratches run along it.</summary>
        public Vector3 Slide;

        /// <summary>How far the patch reaches from its middle line (m).</summary>
        public float Radius;

        /// <summary>0 = untouched, 1 = scraped bare.</summary>
        public float Amount;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Point);
            serializer.SerializeValue(ref HalfLength);
            serializer.SerializeValue(ref Normal);
            serializer.SerializeValue(ref Slide);
            serializer.SerializeValue(ref Radius);
            serializer.SerializeValue(ref Amount);
        }

        public bool Equals(VehicleScrape other) =>
            Point == other.Point && HalfLength == other.HalfLength && Normal == other.Normal && Slide == other.Slide
            && Radius == other.Radius && Amount == other.Amount;

        public override bool Equals(object obj) => obj is VehicleScrape other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Point, HalfLength, Normal, Slide, Radius, Amount);
    }
}
