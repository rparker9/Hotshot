using System;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.Combat;

namespace Hotshot.Characters
{
    /// <summary>
    /// The mod gun a character carries: its four families (ModGun), which form each is on, which forms are
    /// unlocked, each family's ammo pool and magazine, and which family is in hand, if any.
    ///
    /// - The families are SERVER-written (FamilyState): forms change and unlock on the server.
    /// - Which family is in hand is OWNER-written, so switching feels instant. The server still checks every shot
    ///   against the form actually on (CharacterShooting).
    ///
    /// Controls (CharacterControl): a family's key takes it in hand; pressed again, the family moves to its next
    /// unlocked form (a request: the server switches it, and the gun morphs, a quick put-away and draw). Holster
    /// puts the gun away; the scroll wheel steps through the families.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class CharacterLoadout : NetBehaviour
    {
        /// <summary>InHand when no family is in hand.</summary>
        public const int Holstered = -1;
        /// <summary>Number of families (ModGun.FamilyCount).</summary>
        public const int FamilyCount = ModGun.FamilyCount;

        [Tooltip("The mod gun: its families and their forms. The same asset on every character.")]
        [SerializeField] private ModGun gun;

        [Tooltip("Draw the gun as soon as it arrives. Off: spawn holstered (the Player). On: armed (NPCs).")]
        [SerializeField] private bool drawOnSpawn;
        [Tooltip("Which family Draw On Spawn takes in hand (0 Scatter, 1 Precise, 2 Rapid, 3 Heavy).")]
        [SerializeField, Range(0, FamilyCount - 1)] private int spawnFamily = 1;

        private bool _drewFirstGun;   // owner: drew once the families arrived
        private bool _valid;          // the ModGun asset is set up right

        // ============================================================
        // READ (every machine)
        // ============================================================

        public ModGun Gun => gun;

        /// <summary>The families have arrived from the server.</summary>
        public bool IsReady => _valid && _families != null && _families.Count == FamilyCount;

        /// <summary>A family's synced state (default before it arrives).</summary>
        public FamilyState Family(int family) =>
            IsReady && family >= 0 && family < FamilyCount ? _families[family] : default;

        /// <summary>Which family is in hand, or Holstered.</summary>
        public int InHand => _inHand.Value;

        /// <summary>The form a family is on, or null.</summary>
        public WeaponDefinition WeaponOf(int family) =>
            IsReady && family >= 0 && family < FamilyCount ? gun.Form(family, Family(family).Form) : null;

        /// <summary>The form in hand, or null (holstered, or not arrived).</summary>
        public WeaponDefinition InHandWeapon => InHand == Holstered ? null : WeaponOf(InHand);

        /// <summary>A family's name, for the HUD.</summary>
        public string FamilyName(int family) => gun != null ? gun.Get(family)?.name ?? "" : "";

        /// <summary>Rounds in a family's pool, not counting its magazine. Every machine.</summary>
        public int Reserve(int family) => Family(family).Reserve;

        /// <summary>
        /// SERVER: the rounds actually in a family's magazine right now (its ShotValidator's count), or -1 if
        /// unknown. Set by CharacterShooting; FamilyState.Loaded is only the count when its Serial began.
        /// </summary>
        internal Func<int, int> ServerLoadedRounds;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake()
        {
            _families = new NetworkList<FamilyState>();
            _valid = gun != null && gun.IsValid(this);
            if (gun == null) Debug.LogError($"[CharacterLoadout] {name}: no Mod Gun, so no gun.", this);
        }

        public override void OnNetworkSpawn()
        {
            if (!_valid || !IsServer) return;

            _families.Clear();
            for (int f = 0; f < FamilyCount; f++)
            {
                ModGun.Family family = gun.Get(f);
                _families.Add(new FamilyState
                {
                    Form = 0,
                    Unlocked = 1,
                    Loaded = (byte)Mathf.Clamp(gun.Form(f, 0).magazineSize, 0, byte.MaxValue),
                    Reserve = (ushort)Mathf.Clamp(family.startCarried, 0, Mathf.Min(family.maxCarried, ushort.MaxValue)),
                    Serial = FamilyState.NextSerial(),
                });
            }
        }

        public override void OnNetworkDespawn() => DebugCommands.RemoveAll(this);

        /// <summary>OWNER: draw once the families arrive (Draw On Spawn). HOST: the Weapons debug commands.</summary>
        private void Update()
        {
            if (IsServer) RegisterDebugCommands();
            if (!IsOwner || !IsReady) return;

            if (!drawOnSpawn || _drewFirstGun) return;
            _drewFirstGun = true;
            if (InHand == Holstered) _inHand.Value = spawnFamily;
        }

        // ============================================================
        // OWNER: choosing what's in hand
        // ============================================================

        /// <summary>Take this family in hand. Asking for the one already in hand moves it to its next unlocked form.</summary>
        public void Select(int family)
        {
            if (!IsOwner || !IsReady || family < 0 || family >= FamilyCount) return;

            if (InHand == family) NextForm(family);
            else _inHand.Value = family;
        }

        /// <summary>Put the gun away.</summary>
        public void Holster()
        {
            if (IsOwner) _inHand.Value = Holstered;
        }

        /// <summary>The next family (from holstered: the first).</summary>
        public void Cycle()
        {
            if (!IsOwner || !IsReady) return;
            _inHand.Value = InHand == Holstered ? 0 : (InHand + 1) % FamilyCount;
        }

        /// <summary>Ask the server to move a family to its next unlocked form, wrapping round to the base.</summary>
        public void NextForm(int family)
        {
            if (!IsOwner || !IsReady) return;

            FamilyState state = Family(family);
            int count = gun.FormCount(family);
            for (int step = 1; step < count; step++)
            {
                int form = (state.Form + step) % count;
                if (!state.IsUnlocked(form)) continue;
                FormServerRpc(family, form);
                return;
            }
            // Only one form unlocked: nothing to switch to.
        }
    }
}
