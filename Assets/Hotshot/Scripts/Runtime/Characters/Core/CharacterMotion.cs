using System;
using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Characters
{
    /// <summary>
    /// How a character is moving and where it's aiming: what other machines animate their body from.
    /// The owner (CharacterMovement) fills one in every frame; CharacterRoot syncs it as ONE network value,
    /// sent only when something changed. Add a field here when remote bodies need to see something new.
    /// </summary>
    public struct CharacterMotion : INetworkSerializable, IEquatable<CharacterMotion>
    {
        /// <summary>Movement input, -1..1 (x strafe, y forward).</summary>
        public Vector2 Move;
        /// <summary>Horizontal speed over the ground (m/s), the character's own (not the platform it rides).</summary>
        public float Speed;
        /// <summary>Aim heading in degrees (world).</summary>
        public float AimYaw;
        /// <summary>Aim pitch in degrees, down = positive, without recoil.</summary>
        public float AimPitch;
        public bool Grounded;
        public bool Jumping;
        public bool Crouching;
        public bool Sprinting;

        /// <summary>Standing still on the ground, looking ahead.</summary>
        public static CharacterMotion Default => new() { Grounded = true };

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Move);
            serializer.SerializeValue(ref Speed);
            serializer.SerializeValue(ref AimYaw);
            serializer.SerializeValue(ref AimPitch);

            // The four flags in one byte.
            byte flags = 0;
            if (serializer.IsWriter)
                flags = (byte)((Grounded ? 1 : 0) | (Jumping ? 2 : 0) | (Crouching ? 4 : 0) | (Sprinting ? 8 : 0));
            serializer.SerializeValue(ref flags);
            if (serializer.IsReader)
            {
                Grounded = (flags & 1) != 0;
                Jumping = (flags & 2) != 0;
                Crouching = (flags & 4) != 0;
                Sprinting = (flags & 8) != 0;
            }
        }

        /// <summary>Exact comparison: the network value is only sent when this says it changed.</summary>
        public bool Equals(CharacterMotion other) =>
            Move == other.Move && Speed == other.Speed && AimYaw == other.AimYaw && AimPitch == other.AimPitch &&
            Grounded == other.Grounded && Jumping == other.Jumping &&
            Crouching == other.Crouching && Sprinting == other.Sprinting;

        public override bool Equals(object obj) => obj is CharacterMotion other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(Move, Speed, AimYaw, AimPitch, Grounded, Jumping, Crouching, Sprinting);
    }
}
