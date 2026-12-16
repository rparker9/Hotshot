using System;
using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>What a claimant is up to, as everyone sees it: the server's mind decides, every machine shows it.</summary>
    public enum ClaimantMoodKind : byte { Calm, Stalking, Feeding, Eating, Fighting, Fleeing }

    /// <summary>
    /// A claimant's mood, synced (ClaimantMotor) so every machine can show it on the body (ClaimantMass.Looks): what it's
    /// doing, and how hungry and frightened it is, in 16 steps each so small changes don't send anything.
    /// </summary>
    public struct ClaimantMood : INetworkSerializable, IEquatable<ClaimantMood>
    {
        private const float Steps = 15f;

        public ClaimantMoodKind Kind;
        private byte _hunger, _fear;

        public float Hunger => _hunger / Steps;
        public float Fear => _fear / Steps;

        public ClaimantMood(ClaimantMoodKind kind, float hunger, float fear)
        {
            Kind = kind;
            _hunger = (byte)Mathf.RoundToInt(Mathf.Clamp01(hunger) * Steps);
            _fear = (byte)Mathf.RoundToInt(Mathf.Clamp01(fear) * Steps);
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Kind);
            serializer.SerializeValue(ref _hunger);
            serializer.SerializeValue(ref _fear);
        }

        public bool Equals(ClaimantMood other) => Kind == other.Kind && _hunger == other._hunger && _fear == other._fear;
        public override bool Equals(object obj) => obj is ClaimantMood other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Kind, _hunger, _fear);
    }
}
