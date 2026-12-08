using System;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Interaction;

namespace Hotshot.Combat
{
    /// <summary>
    /// A shared store of guns and ammo, e.g. the truck's rack at the tailgate. SERVER-AUTHORITATIVE.
    ///
    /// - The rack: a fixed number of places, each holding a gun (GunItem) or nothing. Guns keep their loaded rounds.
    /// - The ammo stock: rounds per calibre, in the WeaponCatalog's order.
    ///
    /// Using it (E) opens the locker menu for that player only (Opened, on their machine). The menu's actions go
    /// through the player's own carrier (CharacterLoadout), which checks they're still in reach and calls the SERVER
    /// methods here. Put it on its own child of a NetworkObject (it can be a vehicle), at the spot you use it from.
    /// </summary>
    public sealed class GunLocker : Interactable
    {
        [Tooltip("Must be the same catalog the players use.")]
        [SerializeField] private WeaponCatalog catalog;
        [Tooltip("How many guns the rack holds.")]
        [SerializeField, Min(1)] private int capacity = 6;

        [Header("Starting contents")]
        [Tooltip("Guns in the rack at the start, fully loaded.")]
        [SerializeField] private WeaponDefinition[] startGuns = new WeaponDefinition[0];
        [SerializeField] private AmmoStack[] startAmmo = new AmmoStack[0];

        /// <summary>Some rounds of one calibre.</summary>
        [Serializable]
        public struct AmmoStack
        {
            public Calibre calibre;
            [Min(0)] public int rounds;
        }

        /// <summary>How much further than Interact Range a player can be and still use an open menu (m).</summary>
        private const float ReachSlack = 1.5f;

        private NetworkList<GunItem> _rack;   // server-written; GunItem.None = an empty place
        private NetworkList<int> _ammo;       // server-written; rounds per calibre, catalog order

        /// <summary>LOCAL: this machine's player opened this locker. The menu shows it.</summary>
        public static event Action<GunLocker> Opened;

        public WeaponCatalog Catalog => catalog;
        public int Capacity => _rack.Count;

        /// <summary>The gun at this place in the rack, or GunItem.None. Every machine.</summary>
        public GunItem GetRack(int index) => index >= 0 && index < _rack.Count ? _rack[index] : GunItem.None;

        /// <summary>Rounds of this calibre (catalog position) in the locker. Every machine.</summary>
        public int AmmoStock(int calibreIndex) =>
            calibreIndex >= 0 && calibreIndex < _ammo.Count ? _ammo[calibreIndex] : 0;

        protected override string DefaultVerb => "Guns";

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake()
        {
            _rack = new NetworkList<GunItem>();
            _ammo = new NetworkList<int>();
        }

        // Statics survive Play Mode when domain reload is off; start each session clean.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Opened = null;

        public override void OnNetworkSpawn()
        {
            if (catalog == null)
            {
                Debug.LogError($"[GunLocker] {name}: no Weapon Catalog.", this);
                return;
            }
            if (!IsServer) return;

            _rack.Clear();
            for (int i = 0; i < capacity; i++) _rack.Add(GunItem.None);
            int place = 0;
            foreach (WeaponDefinition weapon in startGuns)
            {
                int index = weapon != null ? catalog.IndexOf(weapon) : -1;
                if (index < 0)
                    Debug.LogError($"[GunLocker] {name}: a Start Gun is empty or isn't in the Weapon Catalog.", this);
                else if (place >= capacity)
                    Debug.LogError($"[GunLocker] {name}: more Start Guns than Capacity.", this);
                else
                    _rack[place++] = GunItem.Mint(index, weapon.magazineSize);
            }

            _ammo.Clear();
            for (int i = 0; i < catalog.CalibreCount; i++) _ammo.Add(0);
            foreach (AmmoStack stack in startAmmo)
            {
                int index = stack.calibre != null ? catalog.IndexOf(stack.calibre) : -1;
                if (index < 0) Debug.LogError($"[GunLocker] {name}: a Start Ammo calibre is empty or isn't in the catalog.", this);
                else _ammo[index] += stack.rounds;
            }
        }

        // ============================================================
        // OPENING
        // ============================================================

        /// <summary>SERVER: E on the locker (reach already checked): open the menu on that player's machine.</summary>
        protected override void OnServerInteract(IInteractor interactor, ulong clientId) =>
            OpenTargetRpc(RpcTarget.Single(clientId, RpcTargetUse.Temp));

        [Rpc(SendTo.SpecifiedInParams)]
        private void OpenTargetRpc(RpcParams rpcParams = default) => Opened?.Invoke(this);

        /// <summary>Close enough to use: within Interact Range of the prompt point, plus some slack. Any machine.</summary>
        public bool InReach(Vector3 position) =>
            (PromptPoint - position).sqrMagnitude <= (InteractRange + ReachSlack) * (InteractRange + ReachSlack);

        // ============================================================
        // SERVER: moving guns and ammo
        // ============================================================

        /// <summary>
        /// SERVER: the carrier takes the gun at this rack place. Whatever they carried in that slot takes its place
        /// in the rack (a swap); if they carried nothing there, the place empties.
        /// </summary>
        public void ServerTake(IGunCarrier carrier, int rackIndex)
        {
            if (!RequireServer()) return;
            if (!SameCatalog(carrier) || rackIndex < 0 || rackIndex >= _rack.Count) return;

            GunItem gun = _rack[rackIndex];
            WeaponDefinition weapon = catalog.Get(gun.Weapon);
            if (gun.IsEmpty || weapon == null) return;

            GunItem carried = carrier.ServerGetGun(weapon.slot);
            carrier.ServerSetGun(weapon.slot, gun);
            _rack[rackIndex] = carried;
        }

        /// <summary>SERVER: the carrier puts the gun in this slot into the first empty rack place (none free = refused).</summary>
        public void ServerStore(IGunCarrier carrier, WeaponDefinition.Slot slot)
        {
            if (!RequireServer()) return;
            if (!SameCatalog(carrier)) return;

            GunItem carried = carrier.ServerGetGun(slot);
            if (carried.IsEmpty) return;

            for (int i = 0; i < _rack.Count; i++)
            {
                if (!_rack[i].IsEmpty) continue;
                _rack[i] = carried;
                carrier.ServerSetGun(slot, GunItem.None);
                return;
            }
        }

        /// <summary>SERVER: the carrier takes as many rounds of this calibre as they can carry.</summary>
        public void ServerTakeAmmo(IGunCarrier carrier, int calibreIndex)
        {
            if (!RequireServer()) return;
            if (!SameCatalog(carrier) || calibreIndex < 0 || calibreIndex >= _ammo.Count) return;

            int added = carrier.ServerAddAmmo(catalog.GetCalibre(calibreIndex), _ammo[calibreIndex]);
            if (added > 0) _ammo[calibreIndex] -= added;
        }

        /// <summary>Guns are synced as catalog positions, so the locker and the player must use the same catalog.</summary>
        private bool SameCatalog(IGunCarrier carrier)
        {
            if (carrier != null && carrier.Catalog == catalog) return true;
            Debug.LogError($"[GunLocker] {name}: the player's Weapon Catalog isn't this locker's.", this);
            return false;
        }
    }
}
