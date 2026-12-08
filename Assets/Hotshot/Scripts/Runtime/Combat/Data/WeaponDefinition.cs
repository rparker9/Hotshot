using System;
using UnityEngine;
using UnityEngine.Serialization;
using Hotshot.Audio;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// Static data for one weapon. Every machine has the same asset, so none of this is networked.
    /// </summary>
    [CreateAssetMenu(menuName = "Hotshot/Weapon Definition")]
    public sealed class WeaponDefinition : ScriptableObject
    {
        public enum FireKind
        {
            Hitscan,
            Projectile
        }

        /// <summary>Which set of body animations this weapon uses (Animator WeaponType: 0, 1).</summary>
        public enum HoldType
        {
            Rifle,
            Pistol
        }

        /// <summary>Where it's carried: one of each per player.</summary>
        public enum Slot
        {
            Sidearm,
            LongGun
        }

        [Header("Carrying")]
        [Tooltip("Which carry slot it takes. A player carries one sidearm and one long gun.")]
        public Slot slot = Slot.LongGun;

        [Header("Firing")]
        public FireKind kind = FireKind.Hitscan;
        public bool automatic = false;
        [Unit("s")][Min(0.01f)] public float fireInterval = 0.25f;
        [Tooltip("Rays or projectiles per trigger pull (shotgun > 1)")]
        [Min(1)] public int pelletsPerShot = 1;
        [Tooltip("Half-angle of the spread cone")]
        [Unit("°")][Min(0f)] public float spreadDegrees = 0.5f;

        [Header("Recoil (owner camera kick)")]
        [Unit("°")] public float recoilPitch = 1.5f;
        [Tooltip("Random left/right kick, up to this much either way")]
        [Unit("°")] public float recoilYaw = 0.5f;

        [Header("Ammo")]
        [Tooltip("What it fires. Reloading takes rounds from the player's reserve of this calibre.")]
        public Calibre calibre;
        [Min(1)] public int magazineSize = 8;
        [Unit("s")][Min(0f)] public float reloadTime = 1.5f;
        
        [Tooltip("Time to bring the gun up, and to put it away. No firing, aiming or reloading meanwhile.")]
        [Unit("s")][Min(0f)] public float drawTime = 0.5f;

        [Header("Damage")]
        [Min(0f)] public float damage = 25f;
        [Tooltip("Hitscan max distance; also how far aiming looks")]
        [Unit("m")][Min(0.1f)] public float range = 100f;
        [Tooltip("Hitscan only. X = distance / range (0..1), Y = damage multiplier")]
        public AnimationCurve falloff = AnimationCurve.Constant(0f, 1f, 1f);

        [Header("Impact")]
        [Tooltip("Shove on physics objects (pickups, vehicles) per pellet or projectile, in N·s. " +
                 "Speed change = impulse / mass: 4 moves a 2 kg crate 2 m/s, a 450 kg wagon about 1 cm/s.")]
        [Unit("N·s")][Min(0f)] public float impactImpulse = 4f;

        [Header("Projectile")]
        [Unit("m/s")][Min(0.1f)] public float projectileSpeed = 60f;
        [Tooltip("Multiplier on Physics.gravity. 0 = straight line")]
        public float gravityScale = 1f;
        [Tooltip("0 = raycast, > 0 = sphere cast")]
        [Unit("m")][Min(0f)] public float projectileRadius = 0.05f;
        [Unit("s")][Min(0.1f)] public float lifetime = 5f;
        [Tooltip("> 0 makes impacts explode, with damage falling off linearly to the edge")]
        [Unit("m")][Min(0f)] public float explosionRadius = 0f;
        public GameObject projectileVisual;

        [Header("View: Model")]
        [Tooltip("Gun prefab with WeaponModel on its root (root = the handle, +Z down the barrel). Its Muzzle, " +
                 "Sight and Left Hand Grip points live on the prefab. Spawned in the body's right hand.")]
        public WeaponModel modelPrefab;

        [Header("View: Holding (every body)")]
        [Tooltip("Where the gun's handle sits at the hip, relative to the eyes (x right, y up, z forward). " +
                 "Tune in Play Mode, looking from outside as well as through the camera.")]
        [FormerlySerializedAs("fpHipPosition")]
        [Unit("m")] public Vector3 hipPosition = new(0.14f, -0.2f, 0.22f);
        [Tooltip("The gun's tilt at the hip (pitch, yaw, roll). 0 = barrel straight ahead.")]
        [FormerlySerializedAs("fpHipRotation")]
        [Unit("°")] public Vector3 hipRotation = Vector3.zero;
        [Tooltip("Where the gun model's Sight sits when aiming, relative to the eyes (x right, y up, z forward). " +
                 "Everyone sees this pose, so make it what looks right from OUTSIDE: rifle stock in the shoulder, sight a little below and right " +
                 "of the eye (~0.03, -0.04, 0.15); pistol out at arm's length (~0, -0.05, 0.5). The camera slides by " +
                 "x and y onto the sight line, so keep those to a few cm.")]
        [Unit("m")] public Vector3 adsSightPosition = new(0.03f, -0.04f, 0.15f);
        [Tooltip("How long raising to aim takes (the pose and your zoom)")]
        [Unit("s")][Min(0.01f)] public float adsTime = 0.18f;
        [Tooltip("Camera field of view while aiming, as a fraction of normal")]
        [Range(0.3f, 1f)] public float adsFovMultiplier = 0.8f;

        [Header("View: Sway")]
        [Tooltip("Degrees the gun lags per degree/second of turning")]
        public float swayAmount = 0.015f;
        [Unit("°")] public float swayMax = 4f;
        public float swaySmoothing = 10f;
        [Tooltip("Sway while aiming, as a fraction of normal")]
        [Range(0f, 1f)] public float adsSteadiness = 0.3f;

        [Header("View: Kick")]
        [Tooltip("Per shot, the held gun tips up and comes back (scaled in CharacterWeaponPose). Seen by everyone. " +
                 "Separate from Recoil, which kicks your camera.")]
        [Unit("°")] public float kickUp = 4f;
        [Tooltip("How fast it moves into a kick")]
        public float kickSnappiness = 30f;
        [Tooltip("How fast it settles back")]
        public float kickReturnSpeed = 10f;

        [Header("View: Body Animation")]
        [Tooltip("Which body animations to use (Animator WeaponType): stance, aim and reload clips")]
        public HoldType holdType = HoldType.Rifle;

        [Header("FX (cosmetic, local only)")]
        public Tracer tracerPrefab;
        public GameObject muzzleFlashPrefab;
        public GameObject impactPrefab;

        [Header("Sound (cosmetic, local only)")]
        [Tooltip("Played on every machine once per shot (not per pellet).")]
        public SoundDef fireSound;
        [Tooltip("Sounds through the reload, each at a point in it: 0 = start, 1 = end (e.g. mag out 0.15, mag in " +
                 "0.55, slide 0.85). Both reload animations follow the same progress, so a cue stays on its moment " +
                 "whatever Reload Time is. Cues right at 1 may not play: the reload ends that frame.")]
        public ReloadCue[] reloadSounds = new ReloadCue[0];
        [Tooltip("Played where each bullet or projectile hits a surface.")]
        public SoundDef impactSound;

        /// <summary>One reload sound and when it plays, as a fraction of the reload (0 start, 1 end).</summary>
        [Serializable]
        public struct ReloadCue
        {
            [Range(0f, 1f)] public float at;
            public SoundDef sound;
        }

        public float DamageAt(float distance) => damage * falloff.Evaluate(Mathf.Clamp01(distance / range));

        private void OnValidate()
        {
            if (modelPrefab == null)
                Debug.LogWarning($"[WeaponDefinition] {name}: no Model Prefab, so it's invisible in the hands.", this);
            if (calibre == null)
                Debug.LogWarning($"[WeaponDefinition] {name}: no Calibre, so it can't be reloaded.", this);
            if (fireSound == null)
                Debug.LogWarning($"[WeaponDefinition] {name}: no Fire Sound, so its shots are silent.", this);
            if (reloadSounds.Length == 0)
                Debug.LogWarning($"[WeaponDefinition] {name}: no Reload Sounds, so its reloads are silent.", this);
            for (int i = 0; i < reloadSounds.Length; i++)
                if (reloadSounds[i].sound == null)
                    Debug.LogWarning($"[WeaponDefinition] {name}: Reload Sounds element {i} has no sound.", this);
            if (impactSound == null)
                Debug.LogWarning($"[WeaponDefinition] {name}: no Impact Sound, so its hits are silent.", this);
        }
    }
}