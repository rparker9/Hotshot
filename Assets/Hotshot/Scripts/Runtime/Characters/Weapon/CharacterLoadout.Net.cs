using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.Combat;

namespace Hotshot.Characters
{
    /// <summary>
    /// The network side of CharacterLoadout: what's synced (the families, the family in hand), the server's writes
    /// (forms, unlocks, ammo), the owner's form requests checked on the server, and the host's debug commands.
    /// CharacterLoadout.cs is what everyone reads and the owner's choices.
    /// </summary>
    public sealed partial class CharacterLoadout
    {
        // ============================================================
        // SYNCED STATE
        // ============================================================

        private NetworkList<FamilyState> _families;   // FamilyCount entries, family order (server-written)
        private readonly NetworkVariable<int> _inHand =
            new(Holstered, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        // ============================================================
        // SERVER: forms
        // ============================================================

        [Rpc(SendTo.Server)]
        private void FormServerRpc(int family, int form, RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
            if (TryGetComponent(out CharacterRoot player) && player.ServerRefuseWhileDown("a form change")) return;
            ServerSetForm(family, form);
        }

        /// <summary>SERVER: put a family on one of its unlocked forms. Its pool is shared by every form.</summary>
        public void ServerSetForm(int family, int form)
        {
            if (!RequireServer() || !ServerFamily(family, out FamilyState state)) return;
            if (form == state.Form || gun.Form(family, form) == null || !state.IsUnlocked(form)) return;

            state.Form = (byte)form;
            state.Serial = FamilyState.NextSerial();
            _families[family] = state;
        }

        /// <summary>SERVER: unlock a family's form (a mod). Returns true if it wasn't unlocked before.</summary>
        public bool ServerUnlock(int family, int form)
        {
            if (!RequireServer() || !ServerFamily(family, out FamilyState state)) return false;
            if (form < 0 || form >= gun.FormCount(family) || state.IsUnlocked(form)) return false;

            state.Unlocked |= (byte)(1 << form);
            _families[family] = state;
            return true;
        }

        /// <summary>SERVER: unlock every form of every family.</summary>
        public void ServerUnlockAll()
        {
            if (!RequireServer() || !IsReady) return;
            for (int f = 0; f < FamilyCount; f++)
                for (int form = 0; form < gun.FormCount(f); form++)
                    ServerUnlock(f, form);
        }

        // ============================================================
        // SERVER: ammo
        // ============================================================

        /// <summary>SERVER: add rounds to a family's pool, up to its Max Carried. Returns how many fit.</summary>
        public int ServerAddAmmo(int family, int rounds)
        {
            if (!RequireServer() || !ServerFamily(family, out FamilyState state) || rounds <= 0) return 0;

            int before = state.Ammo;
            state.Ammo = ClampAmmo(family, before + Mathf.Min(rounds, ushort.MaxValue));   // no overflow from int.MaxValue
            if (state.Ammo == before) return 0;
            _families[family] = state;
            return state.Ammo - before;
        }

        /// <summary>SERVER: take one round from a family's pool, for a shot. False if it's empty.</summary>
        public bool ServerSpendRound(int family)
        {
            if (!RequireServer() || !ServerFamily(family, out FamilyState state) || state.Ammo == 0) return false;

            state.Ammo--;
            _families[family] = state;
            return true;
        }

        /// <summary>SERVER: every family's pool full.</summary>
        public void ServerRefill()
        {
            if (!RequireServer() || !IsReady) return;
            for (int f = 0; f < FamilyCount; f++) ServerAddAmmo(f, int.MaxValue);
        }

        // ============================================================
        // HELPERS
        // ============================================================

        /// <summary>SERVER: the family's state, or false (with an error) if there's no such family yet.</summary>
        private bool ServerFamily(int family, out FamilyState state)
        {
            state = default;
            if (!IsReady)
            {
                Debug.LogError($"[CharacterLoadout] {name}: the mod gun isn't set up, so there's no family {family}.", this);
                return false;
            }
            if (family < 0 || family >= FamilyCount) return false;
            state = _families[family];
            return true;
        }

        private ushort ClampAmmo(int family, int rounds) =>
            (ushort)Mathf.Clamp(rounds, 0, Mathf.Min(gun.Get(family).maxCarried, ushort.MaxValue));

        // ============================================================
        // DEBUG (host)
        // ============================================================

        private bool _registeredDebug;

        /// <summary>HOST: once its own player exists, add the Weapons commands. They act on every character.</summary>
        private void RegisterDebugCommands()
        {
            if (_registeredDebug || !IsReady) return;
            if (!TryGetComponent(out CharacterRoot player) || !player.IsLocal) return;
            _registeredDebug = true;

            DebugCommands.Add(this, "Weapons", "Unlock every mod (everyone)", () =>
            {
                foreach (CharacterLoadout loadout in FindObjectsByType<CharacterLoadout>()) loadout.ServerUnlockAll();
            }, hostOnly: true);
            DebugCommands.Add(this, "Weapons", "Refill ammo (everyone)", () =>
            {
                foreach (CharacterLoadout loadout in FindObjectsByType<CharacterLoadout>()) loadout.ServerRefill();
            }, hostOnly: true);
        }
    }
}
