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
                    ? new ShotValidator(def, originTolerance, hitTolerance, burstAllowance, Time.time)
                    : null;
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
            ServerForceCone(origin, ShotAim(origin, hits), vehicle, hurts: false);
            ShotFxClientsRpc(hits);
        }

        /// <summary>The way the shot went: the pellets' average direction (spread evens out).</summary>
        private static Vector3 ShotAim(Vector3 origin, ShotHit[] hits)
        {
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < hits.Length; i++)
            {
                Vector3 way = hits[i].Point - origin;
                if (way.sqrMagnitude > 1e-4f) sum += way.normalized;
            }
            return sum.sqrMagnitude > 1e-6f ? sum.normalized : Vector3.zero;
        }

        /// <summary>
        /// Shove whatever physics objects the shot hit. Re-casts on the server toward each reported point, so it
        /// pushes what's actually there (ignoring us and our vehicle), not whatever the client claims it hit.
        /// </summary>
        private void ServerPushHitBodies(Vector3 origin, ShotHit[] hits, Transform vehicle)
        {
            if (Weapon.impactImpulse <= 0f && Weapon.characterImpulse <= 0f) return;

            for (int i = 0; i < hits.Length; i++)
            {
                if (!hits[i].HitSurface) continue;
                Vector3 toPoint = hits[i].Point - origin;
                float distance = toPoint.magnitude;
                if (!(distance > 0.01f)) continue;   // also rejects NaN
                Vector3 direction = toPoint / distance;

                if (ShotQuery.Cast(origin, direction, 0f, distance + 0.1f, hitMask, transform, vehicle, out RaycastHit hit))
                {
                    // Stopping power falls off with range like damage.
                    float falloff = Weapon.damage.amount > 0f ? Weapon.damage.At(distance) / Weapon.damage.amount : 1f;
                    ImpactPhysics.Push(hit.collider, hit.point, direction, Weapon.impactImpulse, Weapon.characterImpulse * falloff);
                }
            }
        }

        /// <summary>A wave shot: no pellets, the cone is the shot. The way it went is the shooter's (they aim it).</summary>
        [Rpc(SendTo.Server)]
        private void FireWaveServerRpc(NetPosition origin, Vector3 way, RpcParams rpcParams = default)
        {
            if (Weapon == null || Weapon.kind != WeaponDefinition.FireKind.Wave) return;   // they switched away
            if (!(way.sqrMagnitude > 0.5f && way.sqrMagnitude < 1.5f)) return;   // not a direction (also rejects NaN)
            if (!ServerValidateShot(rpcParams.Receive.SenderClientId, origin, 1)) return;

            way.Normalize();
            ServerForceCone(origin, way, SeatedVehicle(), hurts: true);
            WaveFxClientsRpc(way);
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

        // ============================================================
        // SERVER VALIDATION
        // ============================================================

        /// <summary>
        /// Who may shoot, and whether the family has a round, is checked here; whether the shot is plausible is
        /// ShotValidator's job. An accepted shot takes its round from the family's pool.
        /// </summary>
        private bool ServerValidateShot(ulong sender, Vector3 origin, int pelletCount)
        {
            ShotValidator validator = HandValidator;
            if (validator == null || sender != OwnerClientId) return false;
            if (!Mode.CanShoot()) return false;
            if (_player.ServerRefuseWhileDown("a shot")) return false;

            int family = _loadout.InHand;
            if (_loadout.Ammo(family) <= 0)
            {
                ResyncAmmoOwnerRpc(family);
                return false;
            }

            switch (validator.CheckShot(origin, EyePosition, pelletCount, Time.time))
            {
                case ShotValidator.Verdict.Accept:
                    return _loadout.ServerSpendRound(family);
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
        private void ShotFxClientsRpc(ShotHit[] hits)
        {
            HitscanShot?.Invoke(hits);
            ShotSide = Random.Range(-1f, 1f);   // looks only: our own roll, not the shooter's
            Fired?.Invoke();
        }

        [Rpc(SendTo.NotOwner)]
        private void WaveFxClientsRpc(Vector3 way)
        {
            WaveShot?.Invoke(way);
            ShotSide = Random.Range(-1f, 1f);   // looks only: our own roll, not the shooter's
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
