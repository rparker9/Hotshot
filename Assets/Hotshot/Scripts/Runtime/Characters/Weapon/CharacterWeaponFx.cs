using UnityEngine;
using Hotshot.Audio;
using Hotshot.Combat;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// What every shot looks and sounds like at the gun: muzzle flash and gunshot. Runs on every machine, driven by
    /// CharacterShooting.Fired; nothing here affects where shots go or what they hit. What a shot looks like past the
    /// muzzle (tracers, impacts, a wave, projectiles) is its shot type's (Present), which reads MuzzlePosition here.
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
        }

        private void OnDisable()
        {
            _weapon.Fired -= OnFired;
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
