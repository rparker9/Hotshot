using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// One shot on the wire: the owner's claim to the server (CharacterShooting.FireServerRpc), and the server's relay to
    /// everyone else (ShotClientsRpc). Every shot type uses the same message and fills only what it needs; the rest
    /// stays empty and costs a few bytes. Origin is a scene position here and absolute on the wire (NetPosition).
    /// </summary>
    public struct ShotPayload : INetworkSerializable
    {
        /// <summary>Most directions or hits one message carries (more is cut off, both ways).</summary>
        public const int MaxCount = 64;

        /// <summary>Where the shot started: the shooter's eye.</summary>
        public Vector3 Origin;
        /// <summary>The way the shooter aimed (length 1), before spread.</summary>
        public Vector3 Way;
        /// <summary>Projectiles: each pellet's direction (length 1). Null for other shot types.</summary>
        public Vector3[] Directions;
        /// <summary>Hitscan: what each pellet hit. Null for other shot types.</summary>
        public ShotHit[] Hits;
        /// <summary>Homing projectiles: the shooter picked a target (Target, and which of its hitboxes: TargetPart).</summary>
        public bool HasTarget;
        public NetworkObjectReference Target;
        public byte TargetPart;
        /// <summary>How charged it is, 0 to 1 (1 for a gun that doesn't charge). A byte on the wire. The server caps it.</summary>
        public float Charge;
        /// <summary>Held too long: it went off in the shooter's hands. Nothing was fired.</summary>
        public bool Overloaded;
        /// <summary>Server → others: how far (s) the server fast-forwarded its projectiles to meet the shooter's.</summary>
        public float CatchUp;

        /// <summary>A charge as everyone will get it: to the nearest step a byte can hold.</summary>
        public static float RoundCharge(float charge) => Mathf.Round(Mathf.Clamp01(charge) * 255f) / 255f;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            NetPosition.Serialize(s, ref Origin);
            s.SerializeValue(ref Way);

            int dirs = s.IsWriter ? Mathf.Min(Directions?.Length ?? 0, MaxCount) : 0;
            s.SerializeValue(ref dirs);
            if (s.IsReader)
            {
                dirs = Mathf.Clamp(dirs, 0, MaxCount);
                Directions = dirs > 0 ? new Vector3[dirs] : null;
            }
            for (int i = 0; i < dirs; i++) s.SerializeValue(ref Directions[i]);

            int hits = s.IsWriter ? Mathf.Min(Hits?.Length ?? 0, MaxCount) : 0;
            s.SerializeValue(ref hits);
            if (s.IsReader)
            {
                hits = Mathf.Clamp(hits, 0, MaxCount);
                Hits = hits > 0 ? new ShotHit[hits] : null;
            }
            for (int i = 0; i < hits; i++) Hits[i].NetworkSerialize(s);

            s.SerializeValue(ref HasTarget);
            if (HasTarget)
            {
                s.SerializeValue(ref Target);
                s.SerializeValue(ref TargetPart);
            }

            byte charge = s.IsWriter ? (byte)Mathf.RoundToInt(Mathf.Clamp01(Charge) * 255f) : (byte)0;
            s.SerializeValue(ref charge);
            if (s.IsReader) Charge = charge / 255f;
            s.SerializeValue(ref Overloaded);

            s.SerializeValue(ref CatchUp);
        }
    }
}
