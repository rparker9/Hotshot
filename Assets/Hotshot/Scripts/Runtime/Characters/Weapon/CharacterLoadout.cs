using System;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.Combat;

namespace Hotshot.Characters
{
    /// <summary>
    /// The guns a character carries: one sidearm and one long gun (fixed slots), and which one is in hand, if any.
    ///
    /// - The slots are SERVER-written: what you carry is the server's decision (starting guns now, the truck's
    ///   gun locker later).
    /// - Which slot is in hand is OWNER-written, so switching feels instant. The server still checks every shot
    ///   against the gun actually in that slot (CharacterShooting).
    ///
    /// Guns are synced as GunItems: a position in the WeaponCatalog plus the rounds in the magazine.
    ///
    /// Also the ammo carried for reloading: a reserve per calibre (SERVER-written, in the catalog's calibre
    /// order), up to each calibre's Max Carried. The starting guns' calibres start full.
    ///
    /// It's the character's IGunCarrier: a GunLocker moves guns and rounds in and out through it. The locker menu's
    /// actions come here as the owner's requests, and the server checks the character is in reach of that locker.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class CharacterLoadout : NetBehaviour, IGunCarrier
    {
        /// <summary>InHand when no gun is in hand.</summary>
        public const int Holstered = -1;
        /// <summary>Number of slots (WeaponDefinition.Slot): Sidearm = 0, LongGun = 1.</summary>
        public const int SlotCount = 2;

        [Tooltip("Every weapon in the game. Guns are synced as their position in this list.")]
        [SerializeField] private WeaponCatalog catalog;

        [Header("Starting guns (empty = nothing in that slot)")]
        [SerializeField] private WeaponDefinition startSidearm;
        [SerializeField] private WeaponDefinition startLongGun;

        [Tooltip("Draw a gun as soon as the starting guns arrive. Off: spawn holstered (the Player). On: armed (NPCs).")]
        [SerializeField] private bool drawOnSpawn;

        private bool _drewFirstGun;   // owner: drew a gun once the starting guns arrived

        // ============================================================
        // READ (every machine)
        // ============================================================

        /// <summary>The gun in a slot, or GunItem.None.</summary>
        public GunItem Get(int slot) => slot == (int)WeaponDefinition.Slot.Sidearm ? _sidearm.Value : _longGun.Value;
        public GunItem Get(WeaponDefinition.Slot slot) => Get((int)slot);

        /// <summary>Which slot is in hand, or Holstered.</summary>
        public int InHand => _inHand.Value;

        /// <summary>The weapon in hand, or null (holstered, or that slot is empty).</summary>
        public WeaponDefinition InHandWeapon => InHand == Holstered ? null : WeaponOf(Get(InHand));

        /// <summary>Rounds of this calibre carried for reloading (not counting what's loaded). Every machine.</summary>
        public int Reserve(Calibre calibre)
        {
            int index = catalog != null && calibre != null ? catalog.IndexOf(calibre) : -1;
            return index >= 0 && index < _reserve.Count ? _reserve[index] : 0;
        }

        /// <summary>The weapon a gun is, or null for no gun.</summary>
        public WeaponDefinition WeaponOf(GunItem gun) => gun.IsEmpty || catalog == null ? null : catalog.Get(gun.Weapon);

        public WeaponCatalog Catalog => catalog;

        /// <summary>
        /// SERVER: the rounds actually loaded in a slot's gun right now (the server's magazine count), or -1 if
        /// unknown. Set by CharacterShooting; GunItem.Loaded is only the count when the gun arrived.
        /// </summary>
        internal Func<int, int> ServerLoadedRounds;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake() => _reserve = new NetworkList<int>();

        public override void OnNetworkSpawn()
        {
            if (catalog == null)
            {
                Debug.LogError($"[CharacterLoadout] {name}: no Weapon Catalog, so no guns.", this);
                return;
            }
            if (!IsServer) return;

            _reserve.Clear();
            for (int i = 0; i < catalog.CalibreCount; i++) _reserve.Add(0);

            ServerSetSlot(WeaponDefinition.Slot.Sidearm, startSidearm);
            ServerSetSlot(WeaponDefinition.Slot.LongGun, startLongGun);
            if (startSidearm != null) ServerAddAmmo(startSidearm.calibre, int.MaxValue);
            if (startLongGun != null) ServerAddAmmo(startLongGun.calibre, int.MaxValue);
        }

        /// <summary>OWNER: draw a gun once the starting guns arrive; holster if the gun in hand is taken away.</summary>
        private void Update()
        {
            if (!IsOwner) return;

            if (InHand != Holstered && Get(InHand).IsEmpty)
                _inHand.Value = Holstered;

            if (!drawOnSpawn || _drewFirstGun || (Get(0).IsEmpty && Get(1).IsEmpty)) return;
            _drewFirstGun = true;
            if (InHand == Holstered) DrawFirstCarried();
        }

        // ============================================================
        // OWNER: choosing what's in hand
        // ============================================================

        /// <summary>Take this slot's gun in hand. Asking for the one already in hand holsters it.</summary>
        public void Select(WeaponDefinition.Slot slot)
        {
            if (!IsOwner) return;
            int index = (int)slot;

            if (InHand == index) _inHand.Value = Holstered;
            else if (!Get(index).IsEmpty) _inHand.Value = index;
        }

        /// <summary>Switch to the other carried gun, or draw one if holstered.</summary>
        public void Cycle()
        {
            if (!IsOwner) return;

            if (InHand == Holstered)
            {
                DrawFirstCarried();
                return;
            }

            int other = (InHand + 1) % SlotCount;
            if (!Get(other).IsEmpty) _inHand.Value = other;
        }

        /// <summary>The long gun if carried, otherwise the sidearm.</summary>
        private void DrawFirstCarried()
        {
            if (!Get(WeaponDefinition.Slot.LongGun).IsEmpty) _inHand.Value = (int)WeaponDefinition.Slot.LongGun;
            else if (!Get(WeaponDefinition.Slot.Sidearm).IsEmpty) _inHand.Value = (int)WeaponDefinition.Slot.Sidearm;
        }

        // ============================================================
        // GUN LOCKER (owner requests, checked on the server)
        // ============================================================

        /// <summary>OWNER: take the gun at this rack place (swapping out what's in its slot).</summary>
        public void RequestLockerTake(GunLocker locker, int rackIndex)
        {
            if (IsOwner && locker != null) LockerTakeServerRpc(locker, rackIndex);
        }

        /// <summary>OWNER: put the gun in this slot into the locker.</summary>
        public void RequestLockerStore(GunLocker locker, WeaponDefinition.Slot slot)
        {
            if (IsOwner && locker != null) LockerStoreServerRpc(locker, (int)slot);
        }

        /// <summary>OWNER: take as much of this calibre (catalog position) as can be carried.</summary>
        public void RequestLockerAmmo(GunLocker locker, int calibreIndex)
        {
            if (IsOwner && locker != null) LockerAmmoServerRpc(locker, calibreIndex);
        }

        private void OnValidate()
        {
            if (startSidearm != null && startSidearm.slot != WeaponDefinition.Slot.Sidearm)
                Debug.LogWarning($"[CharacterLoadout] {name}: Start Sidearm '{startSidearm.name}' isn't a sidearm.", this);
            if (startLongGun != null && startLongGun.slot != WeaponDefinition.Slot.LongGun)
                Debug.LogWarning($"[CharacterLoadout] {name}: Start Long Gun '{startLongGun.name}' isn't a long gun.", this);
        }
    }
}
