using System;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.Combat;

namespace Hotshot.Characters
{
    /// <summary>
    /// The network side of CharacterLoadout: what's synced (slots, gun in hand, ammo reserve), the server's writes,
    /// and the gun locker requests checked on the server. CharacterLoadout.cs is what everyone reads and the
    /// owner's choices.
    /// </summary>
    public sealed partial class CharacterLoadout
    {
        // ============================================================
        // SYNCED STATE
        // ============================================================

        private const NetworkVariableReadPermission Everyone = NetworkVariableReadPermission.Everyone;

        private readonly NetworkVariable<GunItem> _sidearm =
            new(GunItem.None, Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<GunItem> _longGun =
            new(GunItem.None, Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<int> _inHand =
            new(Holstered, Everyone, NetworkVariableWritePermission.Owner);

        private NetworkList<int> _reserve;    // rounds carried per calibre, catalog order (server-written)

        // ============================================================
        // SERVER: what's carried
        // ============================================================

        /// <summary>SERVER: put a fully loaded gun in a slot, or empty the slot with null.</summary>
        public void ServerSetSlot(WeaponDefinition.Slot slot, WeaponDefinition weapon) =>
            ServerSetSlot(slot, weapon, weapon != null ? weapon.magazineSize : 0);

        /// <summary>SERVER: put a gun with this many rounds loaded in a slot, or empty the slot with null.</summary>
        public void ServerSetSlot(WeaponDefinition.Slot slot, WeaponDefinition weapon, int loaded)
        {
            if (!RequireServer()) return;
            if (catalog == null) return;

            GunItem gun = GunItem.None;
            if (weapon != null)
            {
                if (weapon.slot != slot)
                {
                    Debug.LogError($"[CharacterLoadout] {name}: '{weapon.name}' is a {weapon.slot}, not a {slot}.", this);
                    return;
                }
                int index = catalog.IndexOf(weapon);
                if (index < 0)
                {
                    Debug.LogError($"[CharacterLoadout] {name}: '{weapon.name}' isn't in the Weapon Catalog.", this);
                    return;
                }
                gun = GunItem.Mint(index, loaded);
            }

            ServerSetGun(slot, gun);
        }

        // ============================================================
        // IGunCarrier (SERVER)
        // ============================================================

        public GunItem ServerGetGun(WeaponDefinition.Slot slot)
        {
            GunItem gun = Get(slot);
            int loaded = ServerLoadedRounds != null ? ServerLoadedRounds((int)slot) : -1;
            if (!gun.IsEmpty && loaded >= 0) gun.Loaded = (byte)Mathf.Clamp(loaded, 0, byte.MaxValue);
            return gun;
        }

        public void ServerSetGun(WeaponDefinition.Slot slot, GunItem gun)
        {
            if (!RequireServer()) return;
            if (slot == WeaponDefinition.Slot.Sidearm) _sidearm.Value = gun;
            else _longGun.Value = gun;
        }

        // ============================================================
        // GUN LOCKER (checked on the server)
        // ============================================================

        [Rpc(SendTo.Server)]
        private void LockerTakeServerRpc(NetworkBehaviourReference lockerRef, int rackIndex, RpcParams rpcParams = default)
        {
            if (ServerUsableLocker(lockerRef, rpcParams, out GunLocker locker)) locker.ServerTake(this, rackIndex);
        }

        [Rpc(SendTo.Server)]
        private void LockerStoreServerRpc(NetworkBehaviourReference lockerRef, int slot, RpcParams rpcParams = default)
        {
            if (slot < 0 || slot >= SlotCount) return;
            if (ServerUsableLocker(lockerRef, rpcParams, out GunLocker locker))
                locker.ServerStore(this, (WeaponDefinition.Slot)slot);
        }

        [Rpc(SendTo.Server)]
        private void LockerAmmoServerRpc(NetworkBehaviourReference lockerRef, int calibreIndex, RpcParams rpcParams = default)
        {
            if (ServerUsableLocker(lockerRef, rpcParams, out GunLocker locker)) locker.ServerTakeAmmo(this, calibreIndex);
        }

        /// <summary>SERVER: sent by this player, about a real locker, and they're standing at it.</summary>
        private bool ServerUsableLocker(NetworkBehaviourReference lockerRef, RpcParams rpcParams, out GunLocker locker)
        {
            locker = null;
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return false;
            if (TryGetComponent(out CharacterRoot player) && player.ServerRefuseWhileDown("the gun locker")) return false;
            if (!lockerRef.TryGet(out locker) || locker == null) return false;
            return locker.InReach(transform.position);
        }

        /// <summary>SERVER: add rounds to the reserve, up to the calibre's Max Carried. Returns how many fit.</summary>
        public int ServerAddAmmo(Calibre calibre, int rounds)
        {
            int index = ServerCalibreIndex(calibre);
            if (index < 0 || rounds <= 0) return 0;

            int added = Mathf.Min(rounds, calibre.maxCarried - _reserve[index]);
            if (added <= 0) return 0;
            _reserve[index] += added;
            return added;
        }

        /// <summary>SERVER: take up to this many rounds from the reserve (for a reload). Returns how many there were.</summary>
        public int ServerTakeAmmo(Calibre calibre, int wanted)
        {
            int index = ServerCalibreIndex(calibre);
            if (index < 0 || wanted <= 0) return 0;

            int taken = Mathf.Min(wanted, _reserve[index]);
            if (taken > 0) _reserve[index] -= taken;
            return taken;
        }

        /// <summary>The calibre's slot in the reserve, or -1 with an error if it isn't in the catalog.</summary>
        private int ServerCalibreIndex(Calibre calibre)
        {
            if (!RequireServer()) return -1;
            if (catalog == null || calibre == null) return -1;

            int index = catalog.IndexOf(calibre);
            if (index < 0 || index >= _reserve.Count)
            {
                Debug.LogError($"[CharacterLoadout] {name}: calibre '{calibre.name}' isn't in the Weapon Catalog.", this);
                return -1;
            }
            return index;
        }
    }
}
