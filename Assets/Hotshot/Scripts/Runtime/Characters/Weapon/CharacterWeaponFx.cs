using UnityEngine;
using Hotshot.Audio;
using Hotshot.Combat;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// What a shot looks and sounds like: muzzle flash, gunshot, tracers and impacts, a wave form's front.
    /// Runs on every machine.
    /// Driven by CharacterShooting's events; nothing here affects where shots go or what they hit.
    ///
    /// Also tracks the gun model's muzzle (CharacterWeaponPose reports it), so it knows where shots appear
    /// to come from. There's one gun per character, the one in the body's hands, for everyone including you.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterShooting))]
    public sealed class CharacterWeaponFx : MonoBehaviour
    {
        private CharacterShooting _weapon;

        private Transform _muzzle;

        private CharacterRoot _player;
        private ConcussionWave _wave;   // made at the first wave shot, replayed for each

        private const int ImpactSoundsPerShot = 3;   // a shotgun's pellets land together: a few sounds, not one each

        private void Awake()
        {
            _weapon = GetComponent<CharacterShooting>();
            _player = GetComponent<CharacterRoot>();
        }

        private void OnEnable()
        {
            _weapon.Fired += OnFired;
            _weapon.HitsShown += OnHitscanShot;
            _weapon.WaveShown += OnWaveShot;
        }

        private void OnDisable()
        {
            _weapon.Fired -= OnFired;
            _weapon.HitsShown -= OnHitscanShot;
            _weapon.WaveShown -= OnWaveShot;
        }

        private void OnDestroy()
        {
            if (_wave != null) Destroy(_wave.gameObject);
        }

        // ============================================================
        // MUZZLE (reported by CharacterUpperBodyAnimation)
        // ============================================================

        /// <summary>Called when a gun model spawns in the hands: its muzzle.</summary>
        public void SetModelMuzzle(Transform modelMuzzle)
        {
            if (modelMuzzle != null) _muzzle = modelMuzzle;
        }

        /// <summary>Where shots visually start. Falls back to the eye before a gun has spawned.</summary>
        public Vector3 MuzzlePosition => _muzzle != null ? _muzzle.position : _weapon.EyePosition;

        // ============================================================
        // EFFECTS
        // ============================================================

        private void OnFired()
        {
            PlayMuzzleFlash();
            PlayFromGun(_weapon.Weapon != null ? _weapon.Weapon.sound.fire : null);
        }

        private void OnHitscanShot(ShotHit[] hits)
        {
            WeaponDefinition def = _weapon.Weapon;
            if (def == null) return;   // switched away before the shot arrived
            Vector3 from = MuzzlePosition;
            int sounds = 0;

            for (int i = 0; i < hits.Length; i++)
            {
                if (def.fx.tracer != null)
                    FxPool.Play(def.fx.tracer, from, Quaternion.identity).Init(from, hits[i].Point);

                if (!hits[i].HitSurface)
                    continue;

                // A body shows its own impact and flinches; anything else gets the weapon's impact.
                IHitReactor body = null;
                if (hits[i].HitTarget && TryGetHitbox(hits[i], out Hitbox hitbox))
                {
                    body = HitReactions.Of(hitbox);
                    body?.Flinch(hits[i].Point, (hits[i].Point - from).normalized,
                                 HitReactions.Strength(def.damage.amount * hitbox.Multiplier));
                }
                if (HitReactions.PlayImpact(body, def.fx.impact, def.sound.impact, hits[i].Point, hits[i].Normal,
                                            withSound: sounds < ImpactSoundsPerShot))
                    sounds++;
            }
        }

        /// <summary>A wave shot: it sweeps out from the shooter's eye along the way it went (the cone that hit).</summary>
        private void OnWaveShot(Vector3 way)
        {
            if (_weapon.Weapon == null || _weapon.Weapon.shot is not WaveShot wave) return;   // switched away
            if (wave.material == null && wave.dustMaterial == null) return;   // WaveShot warns
            if (_wave == null) _wave = ConcussionWave.Create($"{name} Wave");
            _wave.Play(wave.material, wave.dustMaterial, wave.dust, _weapon.EyePosition, way, wave.cone.length, wave.cone.angle,
                       wave.cone.angle * wave.cone.aspect, wave.sweepTime, transform);
        }

        /// <summary>The hitbox a hit reports, on this machine's copy of the target (gone if it despawned).</summary>
        private static bool TryGetHitbox(in ShotHit hit, out Hitbox hitbox)
        {
            hitbox = null;
            return hit.Target.TryGet(out Unity.Netcode.NetworkObject target) && target != null &&
                   target.TryGetComponent(out Health health) && health.TryGetHitbox(hit.HitboxIndex, out hitbox);
        }

        /// <summary>
        /// A sound from the gun (a shot). Yours play in 2D, in your head (the gun is right at your ear, where
        /// 3D panning would only wobble as you aim). Everyone else's play in 3D at the muzzle you see.
        /// </summary>
        private void PlayFromGun(SoundDef sound)
        {
            if (sound == null) return;   // WeaponDefinition warns about missing sounds

            // Your own gun, at your ear. Not an NPC's on the server that owns it: that's out in the world.
            if (_player != null && _player.IsLocal) AudioService.Play2D(sound);
            else AudioService.PlayAt(sound, MuzzlePosition);
        }

        /// <summary>
        /// One flash per shot (not per pellet), parented to the muzzle so it points down the barrel
        /// and stays on the gun while it plays. Make the flash prefab face +Z. Pooled: it goes back when its
        /// particles finish, so none of its systems should loop.
        /// </summary>
        private void PlayMuzzleFlash()
        {
            GameObject prefab = _weapon.Weapon != null ? _weapon.Weapon.fx.muzzleFlash : null;
            if (prefab == null) return;

            if (_muzzle != null) FxPool.Play(prefab, _muzzle.position, _muzzle.rotation, _muzzle);
            else FxPool.Play(prefab, MuzzlePosition, Quaternion.LookRotation(transform.forward));
        }
    }
}
