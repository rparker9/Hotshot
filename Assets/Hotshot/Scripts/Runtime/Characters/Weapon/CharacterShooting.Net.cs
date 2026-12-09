using System;
using Unity.Netcode;
using UnityEngine;
using Random = UnityEngine.Random;
using Hotshot.Combat;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// The network side of CharacterShooting: the synced aiming/reloading state, the shot and reload requests the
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
        private readonly NetworkVariable<bool> _reloading = new(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        // ============================================================
        // SERVER STATE
        // ============================================================

        // ---- Server ----
        private readonly ShotValidator[] _validators = new ShotValidator[CharacterLoadout.SlotCount];   // per slot
        private readonly ushort[] _serverSerial = new ushort[CharacterLoadout.SlotCount];
        private int _serverHand = CharacterLoadout.Holstered;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        public override void OnNetworkSpawn()
        {
            _reloading.OnValueChanged += OnReloadingChanged;
        }

        public override void OnNetworkDespawn()
        {
            _reloading.OnValueChanged -= OnReloadingChanged;
        }

        /// <summary>Everyone but the owner: a reload started (the owner raised ReloadStarted in Reload()).</summary>
        private void OnReloadingChanged(bool was, bool now)
        {
            if (IsOwner || !now) return;
            _reloadSeenTime = Time.time;
            ReloadStarted?.Invoke();
        }

        // ============================================================
        // SERVER: GUNS AND RELOADS
        // ============================================================

        /// <summary>
        /// SERVER: one validator per slot, rebuilt (with that gun's loaded rounds) whenever a different gun goes in
        /// the slot. Putting a gun away mid-reload cancels its reload, as it does on the owner. A reload that has
        /// run its time is finished here with rounds from the character's reserve.
        /// </summary>
        private void ServerTrackGuns()
        {
            for (int s = 0; s < CharacterLoadout.SlotCount; s++)
            {
                GunItem gun = _loadout.Get(s);
                if (gun.Serial == _serverSerial[s]) continue;
                _serverSerial[s] = gun.Serial;

                WeaponDefinition def = _loadout.WeaponOf(gun);
                _validators[s] = def != null
                    ? new ShotValidator(def, gun.Loaded, originTolerance, hitTolerance, burstAllowance, Time.time)
                    : null;
            }

            int hand = _loadout.InHand;
            if (hand != _serverHand)
            {
                if (_serverHand != CharacterLoadout.Holstered) _validators[_serverHand]?.CancelReload();
                _serverHand = hand;
            }

            // A reload that has run its time takes its rounds from the reserve.
            for (int s = 0; s < CharacterLoadout.SlotCount; s++)
            {
                ShotValidator validator = _validators[s];
                if (validator == null || !validator.ReloadDue(Time.time)) continue;

                WeaponDefinition def = _loadout.WeaponOf(_loadout.Get(s));
                int taken = def != null ? _loadout.ServerTakeAmmo(def.calibre, validator.RoundsMissing) : 0;
                validator.FinishReload(taken);
            }
        }

        /// <summary>SERVER: the validator for the gun in hand, or null.</summary>
        private ShotValidator HandValidator =>
            _loadout.InHand == CharacterLoadout.Holstered ? null : _validators[_loadout.InHand];

        // ============================================================
        // RPCs (server)
        // ============================================================

        [Rpc(SendTo.Server)]
        private void FireHitscanServerRpc(NetPosition origin, ShotHit[] hits, RpcParams rpcParams = default)
        {
            if (!ServerValidateShot(rpcParams.Receive.SenderClientId, origin, hits?.Length ?? 0)) return;

            Transform vehicle = SeatedVehicle();
            for (int i = 0; i < hits.Length; i++)
            {
                if (!hits[i].HitTarget) continue;
                if (!hits[i].Target.TryGet(out NetworkObject target) || !target.TryGetComponent(out Health health)) continue;
                if (HandValidator.TryGetHitDamage(origin, hits[i], health, OwnerClientId,
                                               lineOfSightBlockers, transform, vehicle, out DamageInfo damage))
                    health.ServerApplyDamage(damage);
            }

            ServerPushHitBodies(origin, hits, vehicle);
            ShotFxClientsRpc(hits);
        }

        /// <summary>
        /// Shove whatever physics objects the shot hit. Re-casts on the server toward each reported point, so it
        /// pushes what's actually there (ignoring us and our vehicle), not whatever the client claims it hit.
        /// </summary>
        private void ServerPushHitBodies(Vector3 origin, ShotHit[] hits, Transform vehicle)
        {
            if (Weapon.impactImpulse <= 0f) return;

            for (int i = 0; i < hits.Length; i++)
            {
                if (!hits[i].HitSurface) continue;
                Vector3 toPoint = hits[i].Point - origin;
                float distance = toPoint.magnitude;
                if (!(distance > 0.01f)) continue;   // also rejects NaN
                Vector3 direction = toPoint / distance;

                if (ShotQuery.Cast(origin, direction, 0f, distance + 0.1f, hitMask, transform, vehicle, out RaycastHit hit))
                    ImpactPhysics.Push(hit.collider, hit.point, direction, Weapon.impactImpulse);
            }
        }

        [Rpc(SendTo.Server)]
        private void FireProjectileServerRpc(NetPosition origin, Vector3[] dirs, RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            if (!ServerValidateShot(sender, origin, dirs?.Length ?? 0)) return;

            // The shooter's copy started half a round trip ago: skip ahead to match it.
            float catchUp = Mathf.Min(HalfRttSeconds(sender), MaxCatchUp);
            Transform vehicle = SeatedVehicle();

            for (int i = 0; i < dirs.Length; i++)
            {
                if (!(dirs[i].sqrMagnitude >= 0.5f)) continue;   // not a real direction (also rejects NaN)
                ProjectileSystem.Instance.Spawn(Weapon, origin, dirs[i], hitMask, transform, vehicle,
                                                OwnerClientId, authoritative: true, catchUp, origin);
            }

            SpawnProjectilesClientsRpc(origin, dirs, catchUp);
        }

        [Rpc(SendTo.Server)]
        private void ReloadServerRpc(RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
            if (_player.ServerRefuseWhileDown("a reload")) return;
            HandValidator?.BeginReload(Time.time);
        }

        // ============================================================
        // SERVER VALIDATION
        // ============================================================

        /// <summary>Who may shoot is checked here; whether the shot is plausible is ShotValidator's job.</summary>
        private bool ServerValidateShot(ulong sender, Vector3 origin, int pelletCount)
        {
            ShotValidator validator = HandValidator;
            if (validator == null || sender != OwnerClientId) return false;
            if (!Mode.CanShoot()) return false;
            if (_player.ServerRefuseWhileDown("a shot")) return false;

            switch (validator.CheckShot(origin, EyePosition, pelletCount, Time.time))
            {
                case ShotValidator.Verdict.Accept:
                    return true;
                case ShotValidator.Verdict.RejectAndResync:
                    SyncAmmoOwnerRpc(_loadout.InHand, validator.Ammo);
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
        private void ShotFxClientsRpc(ShotHit[] hits)
        {
            HitscanShot?.Invoke(hits);
            Fired?.Invoke();
        }

        [Rpc(SendTo.NotOwner)]
        private void SpawnProjectilesClientsRpc(NetPosition origin, Vector3[] dirs, float serverCatchUp)
        {
            if (Weapon == null) return;   // they switched away before this arrived

            float catchUp = Mathf.Min(serverCatchUp + (IsServer ? 0f : HalfRttSeconds(NetworkManager.ServerClientId)), MaxCatchUp);
            Vector3 visualStart = MuzzlePosition;
            Transform vehicle = SeatedVehicle();

            for (int i = 0; i < dirs.Length; i++)
                ProjectileSystem.Instance.Spawn(Weapon, origin, dirs[i], hitMask, transform, vehicle,
                                                OwnerClientId, authoritative: false, catchUp, visualStart);

            Fired?.Invoke();
        }

        /// <summary>
        /// Corrects the owner's predicted ammo after the server rejected a shot.
        /// Can be off by one if more shots are in flight; the next reload resyncs it.
        /// </summary>
        [Rpc(SendTo.Owner)]
        private void SyncAmmoOwnerRpc(int slot, int serverAmmo) => _ammo[slot] = serverAmmo;

        // ============================================================
        // HELPERS
        // ============================================================

        /// <summary>Owner: keep the synced aiming/reloading in step (NetworkVariables only send on change).</summary>
        private void PublishViewState()
        {
            if (!IsArmed && _aiming.Value) _aiming.Value = false;
            if (_reloading.Value != IsReloading) _reloading.Value = IsReloading;
        }

        private float HalfRttSeconds(ulong clientId)
        {
            if (clientId == NetworkManager.LocalClientId) return 0f;
            return NetworkManager.NetworkConfig.NetworkTransport.GetCurrentRtt(clientId) * 0.0005f; // ms -> s, halved
        }
    }
}
