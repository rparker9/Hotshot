using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Core
{
    /// <summary>
    /// This machine's world origin: where its scene's (0, 0, 0) sits in the shared, absolute world.
    /// Today it never moves (Offset is zero). The floating origin will move it to keep the world near this
    /// machine's player; then only this class and NetPosition need to change.
    /// </summary>
    public static class WorldOrigin
    {
        /// <summary>The absolute position of this machine's scene origin.</summary>
        public static Vector3 Offset { get; private set; } = Vector3.zero;

        /// <summary>A position in this machine's scene, as an absolute world position.</summary>
        public static Vector3 ToAbsolute(Vector3 local) => local + Offset;

        /// <summary>An absolute world position, in this machine's scene.</summary>
        public static Vector3 ToLocal(Vector3 absolute) => absolute - Offset;

        // Statics survive Play Mode when domain reload is off; start each session at zero.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Offset = Vector3.zero;
    }

    /// <summary>
    /// A world position that crosses the network: an RPC parameter or a field of a synced struct. Code on each
    /// machine only ever sees its own scene's position (Local, or just use it as a Vector3); on the wire it's
    /// absolute (WorldOrigin), so machines whose scenes are shifted differently still agree.
    ///
    /// Rule: every world POSITION sent over the network goes through this (directions and normals don't: they
    /// don't change when the origin moves). In a struct, call NetPosition.Serialize on the Vector3 field.
    /// </summary>
    public struct NetPosition : INetworkSerializable
    {
        /// <summary>The position in this machine's scene.</summary>
        public Vector3 Local;

        public NetPosition(Vector3 local) => Local = local;

        public static implicit operator NetPosition(Vector3 local) => new(local);
        public static implicit operator Vector3(NetPosition position) => position.Local;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter =>
            Serialize(serializer, ref Local);

        /// <summary>
        /// Serialize a scene position as an absolute one: for Vector3 position fields inside synced structs.
        /// (Absolute is sent as floats for now; when the floating origin lands this becomes doubles or a cell +
        /// offset, here, without changing any caller.)
        /// </summary>
        public static void Serialize<T>(BufferSerializer<T> serializer, ref Vector3 local) where T : IReaderWriter
        {
            Vector3 absolute = serializer.IsWriter ? WorldOrigin.ToAbsolute(local) : default;
            serializer.SerializeValue(ref absolute);
            if (serializer.IsReader) local = WorldOrigin.ToLocal(absolute);
        }
    }
}
