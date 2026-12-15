using System;
using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Characters
{
    /// <summary>
    /// One mod gun family as a character's loadout syncs it: which form is on, which forms are unlocked, the ammo
    /// pool, and the magazine. A few bytes; the server writes it.
    ///
    /// Loaded is the magazine when this Serial began (a new form, or a refill), not live: the owner predicts the
    /// magazine from there and the server's ShotValidator counts it. A new Serial means "start counting again".
    /// </summary>
    public struct FamilyState : INetworkSerializable, IEquatable<FamilyState>
    {
        /// <summary>The form on, as its position in the family.</summary>
        public byte Form;
        /// <summary>One bit per form: unlocked. Bit 0, the base, is always set.</summary>
        public byte Unlocked;
        /// <summary>Rounds in the magazine when this Serial began.</summary>
        public byte Loaded;
        /// <summary>Rounds in the family's pool, not counting the magazine.</summary>
        public ushort Reserve;
        /// <summary>Changes whenever the form changes or the magazine is set anew.</summary>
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
            serializer.SerializeValue(ref Loaded);
            serializer.SerializeValue(ref Reserve);
            serializer.SerializeValue(ref Serial);
        }

        public bool Equals(FamilyState other) =>
            Form == other.Form && Unlocked == other.Unlocked && Loaded == other.Loaded &&
            Reserve == other.Reserve && Serial == other.Serial;
        public override bool Equals(object obj) => obj is FamilyState other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Form, Unlocked, Loaded, Reserve, Serial);
    }
}
