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

        /// <summary>
        /// SERVER: put a family on one of its unlocked forms. The magazine carries over (as much as the new form's
        /// magazine holds; the rest goes back in the pool).
        /// </summary>
        public void ServerSetForm(int family, int form)
        {
            if (!RequireServer() || !ServerFamily(family, out FamilyState state)) return;
            if (form == state.Form) return;
            WeaponDefinition next = gun.Form(family, form);
            if (next == null || !state.IsUnlocked(form)) return;

            int loaded = ServerLoaded(family, state);
            int fits = Mathf.Min(loaded, next.magazineSize);
            state.Reserve = ClampReserve(family, state.Reserve + (loaded - fits));
            state.Loaded = (byte)Mathf.Clamp(fits, 0, byte.MaxValue);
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

            int before = state.Reserve;
            state.Reserve = ClampReserve(family, before + rounds);
            if (state.Reserve == before) return 0;
            _families[family] = state;
            return state.Reserve - before;
        }

        /// <summary>SERVER: take up to this many rounds from a family's pool (for a reload). Returns how many there were.</summary>
        public int ServerTakeAmmo(int family, int wanted)
        {
            if (!RequireServer() || !ServerFamily(family, out FamilyState state) || wanted <= 0) return 0;

            int taken = Mathf.Min(wanted, state.Reserve);
            if (taken <= 0) return 0;
            state.Reserve = (ushort)(state.Reserve - taken);
            _families[family] = state;
            return taken;
        }

        /// <summary>SERVER: every family's pool full and its magazine full.</summary>
        public void ServerRefill()
        {
            if (!RequireServer() || !IsReady) return;
            for (int f = 0; f < FamilyCount; f++)
            {
                FamilyState state = _families[f];
                state.Reserve = ClampReserve(f, int.MaxValue);
                state.Loaded = (byte)Mathf.Clamp(gun.Form(f, state.Form).magazineSize, 0, byte.MaxValue);
                state.Serial = FamilyState.NextSerial();   // a new magazine count: everyone starts counting again
                _families[f] = state;
            }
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

        /// <summary>SERVER: what's really in a family's magazine (the validator's count), else what it began with.</summary>
        private int ServerLoaded(int family, FamilyState state)
        {
            int live = ServerLoadedRounds != null ? ServerLoadedRounds(family) : -1;
            return live >= 0 ? live : state.Loaded;
        }

        private ushort ClampReserve(int family, int rounds) =>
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
