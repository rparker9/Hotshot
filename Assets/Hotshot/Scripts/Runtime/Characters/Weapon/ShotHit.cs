using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>One hitscan result: client -> server (for damage) and server -> others (for FX).
    /// Point is a scene position here and absolute on the wire (NetPosition).</summary>
    public struct ShotHit : INetworkSerializable
    {
        public Vector3 Point;          // impact point, or the max-range end point on a miss
        public Vector3 Normal;
        public bool HitSurface;
        public bool HitTarget;         // hit a Hitbox
        public NetworkObjectReference Target;
        public byte HitboxIndex;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            NetPosition.Serialize(s, ref Point);
            s.SerializeValue(ref Normal);
            s.SerializeValue(ref HitSurface);
            s.SerializeValue(ref HitTarget);
            if (HitTarget)
            {
                s.SerializeValue(ref Target);
                s.SerializeValue(ref HitboxIndex);
            }
        }
    }
}
