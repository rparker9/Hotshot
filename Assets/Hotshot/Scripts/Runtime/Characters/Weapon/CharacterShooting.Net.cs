using System;
using Unity.Netcode;
using UnityEngine;
using Random = UnityEngine.Random;
using Hotshot.Combat;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// The network side of CharacterShooting: the synced aiming state, the shot requests the
    /// server checks (ShotValidator), and what it relays to everyone else. CharacterShooting.cs is the owner's
    /// firing, reloading and gun handling, and what every machine reads.
    /// </summary>
    public sealed partial class CharacterShooting
    {
        // ============================================================
        // SYNCED STATE
        // ============================================================

        // ---- Synced presentation state (owner writes; CharacterWeaponPose and the animation read it) ----
        private readonly NetworkVariable<bool> _aiming = new(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        // ============================================================
        // SERVER STATE
        // ============================================================

        // ---- Server ----
        private readonly ShotValidator[] _validators = new ShotValidator[CharacterLoadout.FamilyCount];   // per family
        private readonly BarrelSpin _serverSpin = new();   // from the shots it accepted; caps how fast they may come
        private readonly ushort[] _serverSerial = new ushort[CharacterLoadout.FamilyCount];

        // ============================================================
        // SERVER: GUNS
        // ============================================================

        /// <summary>SERVER: one validator per family, rebuilt whenever its Serial changes (a new form).</summary>
        private void ServerTrackGuns()
        {
            if (!_loadout.IsReady) return;
            for (int f = 0; f < CharacterLoadout.FamilyCount; f++)
            {
                FamilyState family = _loadout.Family(f);
                if (family.Serial == _serverSerial[f]) continue;
                _serverSerial[f] = family.Serial;

                WeaponDefinition def = _loadout.WeaponOf(f);
                _validators[f] = def != null
                    ? new ShotValidator(def, _serverSpin, originTolerance, burstAllowance, Time.time)
                    : null;
            }
        }

        /// <summary>SERVER: the validator for the gun in hand, or null.</summary>
        private ShotValidator HandValidator =>
            _loadout.InHand == CharacterLoadout.Holstered ? null : _validators[_loadout.InHand];

        // ============================================================
        // RPCs (server)
        // ============================================================

        /// <summary>
        /// Every shot, whatever its type. The gun in hand's shot type checks the message is well formed for it (a
        /// switch race can send one type's message to another: it's dropped), then the shot is validated and its round
        /// spent, then the shot type applies it and it's relayed to everyone else.
        /// </summary>
        [Rpc(SendTo.Server)]
        private void FireServerRpc(ShotPayload shot, RpcParams rpcParams = default)
        {
            WeaponDefinition def = Weapon;
            if (def == null || def.shot == null) return;   // they switched away (a missing Shot is logged on fire)
            if (shot.Overloaded ? !def.firing.Charges || !def.shot.CanOverload : !def.shot.ServerCheck(def, ref shot)) return;
            shot.Charge = ServerCharge(def, shot.Charge);
            if (!ServerValidateShot(rpcParams.Receive.SenderClientId, shot.Origin, def.firing.RoundsAt(shot.Charge))) return;

            if (shot.Overloaded) def.shot.ServerOverload(def, this, shot);
            else def.shot.ServerFire(def, this, ref shot);
            ShotClientsRpc(shot);
        }

        // ============================================================
        // SERVER VALIDATION
        // ============================================================

        /// <summary>
        /// Who may shoot, and whether the family has a round, is checked here; whether the shot is plausible is
        /// ShotValidator's job. An accepted shot takes its rounds from the family's pool.
        /// </summary>
        private bool ServerValidateShot(ulong sender, Vector3 origin, int rounds)
        {
            ShotValidator validator = HandValidator;
            if (validator == null || sender != OwnerClientId) return false;
            if (!Mode.CanShoot()) return false;
            if (_player.ServerRefuseWhileDown("a shot")) return false;

            int family = _loadout.InHand;
            if (_loadout.Ammo(family) < rounds)
            {
                ResyncAmmoOwnerRpc(family);
                return false;
            }

            switch (validator.CheckShot(origin, EyePosition, Time.time))
            {
                case ShotValidator.Verdict.Accept:
                    return _loadout.ServerSpendRounds(family, rounds);
                case ShotValidator.Verdict.RejectAndResync:
                    ResyncAmmoOwnerRpc(family);
                    return false;
                default:
                    return false;
            }
        }

        // ============================================================
        // RPCs (server -> clients)
        // ============================================================

        // NotOwner = everyone except the shooter (the host included, if the host didn't fire).
        [Rpc(SendTo.NotOwner)]
        private void ShotClientsRpc(ShotPayload shot)
        {
            WeaponDefinition def = Weapon;
            if (def != null) _spin.Fired(def.firing, Time.time);
            if (def != null && def.shot != null && !shot.Overloaded) def.shot.Present(def, this, shot);   // gone: they switched away before this arrived
            ShotCharge = shot.Charge;
            ShotSide = Random.Range(-1f, 1f);   // looks only: our own roll, not the shooter's
            Fired?.Invoke();
        }

        /// <summary>
        /// The server refused one of our shots (too fast, or the pool was empty): it will never be counted, so
        /// show the synced pool as it is. Shots still in flight are briefly shown one high.
        /// </summary>
        [Rpc(SendTo.Owner)]
        private void ResyncAmmoOwnerRpc(int family)
        {
            if (family >= 0 && family < _uncounted.Length) _uncounted[family] = 0;
        }

        // ============================================================
        // HELPERS
        // ============================================================

        /// <summary>Owner: drop the synced aim once the gun isn't out (NetworkVariables only send on change).</summary>
        private void PublishViewState()
        {
            if (!IsArmed && _aiming.Value) _aiming.Value = false;
        }

        private float HalfRttSeconds(ulong clientId)
        {
            if (clientId == NetworkManager.LocalClientId) return 0f;
            return NetworkManager.NetworkConfig.NetworkTransport.GetCurrentRtt(clientId) * 0.0005f; // ms -> s, halved
        }
    }
}
