using System;
using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Characters
{
    /// <summary>
    /// One mod gun family as a character's loadout syncs it: which form is on, which forms are unlocked, and the
    /// ammo pool. A few bytes; the server writes it (every accepted shot takes a round from Ammo).
    /// </summary>
    public struct FamilyState : INetworkSerializable, IEquatable<FamilyState>
    {
        /// <summary>The form on, as its position in the family.</summary>
        public byte Form;
        /// <summary>One bit per form: unlocked. Bit 0, the base, is always set.</summary>
        public byte Unlocked;
        /// <summary>Rounds in the family's pool. Every shot takes one.</summary>
        public ushort Ammo;
        /// <summary>Changes whenever the form changes: a different gun in hand (it morphs, and its checks start anew).</summary>
        public ushort Serial;

        public bool IsUnlocked(int form) => form >= 0 && form < 8 && (Unlocked & (1 << form)) != 0;

        private static ushort s_lastSerial;

        /// <summary>SERVER: a serial no other family state has. 0 is kept for "nothing yet".</summary>
        public static ushort NextSerial()
        {
            if (++s_lastSerial == 0) s_lastSerial = 1;
            return s_lastSerial;
        }

        // Statics survive Play Mode when domain reload is off; start each session clean.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => s_lastSerial = 0;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Form);
            serializer.SerializeValue(ref Unlocked);
            serializer.SerializeValue(ref Ammo);
            serializer.SerializeValue(ref Serial);
        }

        public bool Equals(FamilyState other) =>
            Form == other.Form && Unlocked == other.Unlocked && Ammo == other.Ammo && Serial == other.Serial;
        public override bool Equals(object obj) => obj is FamilyState other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Form, Unlocked, Ammo, Serial);
    }
}
