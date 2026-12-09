using UnityEngine;
using Hotshot.Audio;
using Hotshot.Combat;

namespace Hotshot.Characters
{
    /// <summary>
    /// What a shot looks and sounds like: muzzle flash, gunshot, tracers, impacts, and the reload sound.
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

        private void Awake()
        {
            _weapon = GetComponent<CharacterShooting>();
            _player = GetComponent<CharacterRoot>();
        }

        private void OnEnable()
        {
            _weapon.Fired += OnFired;
            _weapon.HitscanShot += OnHitscanShot;
            _weapon.ReloadStarted += OnReloadStarted;
        }

        private void OnDisable()
        {
            _weapon.Fired -= OnFired;
            _weapon.HitscanShot -= OnHitscanShot;
            _weapon.ReloadStarted -= OnReloadStarted;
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
            PlayFromGun(_weapon.Weapon != null ? _weapon.Weapon.fireSound : null);
        }

        // ---- Reload sounds ----
        private const float NotReloading = 2f;
        private float _lastReloadProgress = NotReloading;   // progress already played up to; NotReloading = idle

        private void OnReloadStarted() => _lastReloadProgress = -1f;   // so a cue at 0 plays too

        /// <summary>Each reload cue plays as the reload's progress passes its point. Stops if the reload does.</summary>
        private void Update()
        {
            if (_lastReloadProgress == NotReloading) return;

            WeaponDefinition def = _weapon.Weapon;
            if (def == null || !_weapon.IsReloadingShown)
            {
                _lastReloadProgress = NotReloading;
                return;
            }

            float progress = _weapon.ReloadProgress;
            foreach (WeaponDefinition.ReloadCue cue in def.reloadSounds)
                if (cue.at > _lastReloadProgress && cue.at <= progress)
                    PlayFromGun(cue.sound);
            _lastReloadProgress = progress;
        }

        private void OnHitscanShot(ShotHit[] hits)
        {
            WeaponDefinition def = _weapon.Weapon;
            if (def == null) return;   // switched away before the shot arrived
            Vector3 from = MuzzlePosition;

            for (int i = 0; i < hits.Length; i++)
            {
                if (def.tracerPrefab != null)
                    Instantiate(def.tracerPrefab).Init(from, hits[i].Point);

                if (!hits[i].HitSurface) 
                    continue;

                if (def.impactPrefab != null)
                    Destroy(Instantiate(def.impactPrefab, hits[i].Point, Quaternion.LookRotation(hits[i].Normal)), 3f);
                if (def.impactSound != null)
                    AudioService.PlayAt(def.impactSound, hits[i].Point);
            }
        }

        /// <summary>
        /// A sound from the gun (shot, reload). Yours play in 2D, in your head (the gun is right at your ear, where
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
        /// and stays on the gun while it plays. Make the flash prefab face +Z.
        /// </summary>
        private void PlayMuzzleFlash()
        {
            GameObject prefab = _weapon.Weapon != null ? _weapon.Weapon.muzzleFlashPrefab : null;
            if (prefab == null) return;

            GameObject flash = _muzzle != null
                ? Instantiate(prefab, _muzzle.position, _muzzle.rotation, _muzzle)
                : Instantiate(prefab, MuzzlePosition, Quaternion.LookRotation(transform.forward));
            Destroy(flash, 3f);
        }
    }
}
