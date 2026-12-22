using Unity.Netcode;
using UnityEngine;
using UnityEngine.Serialization;
using Hotshot.Audio;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// Static data for one weapon: one form of a mod gun family (ModGun). Every machine has the same asset, so none
    /// of this is networked. Its name is what the HUD shows. No magazine and no reloading: each shot takes a
    /// round straight from its family's pool.
    /// </summary>
    [CreateAssetMenu(menuName = "Hotshot/Weapon Definition")]
    public sealed class WeaponDefinition : ScriptableObject
    {
        public enum FireKind
        {
            Hitscan,
            Projectile,
            Wave   // no pellets: the force cone is the shot, and does the damage (the Concusser)
        }

        [Header("Firing")]
        public FireKind kind = FireKind.Hitscan;
        public bool automatic = false;
        [Unit("s")][Min(0.01f)] public float fireInterval = 0.25f;
        [Tooltip("Rays or projectiles per trigger pull (shotgun > 1)")]
        [Min(1)] public int pelletsPerShot = 1;
        [Tooltip("Half-angle of the spread cone, aimed down sights")]
        [Unit("°")][Min(0f)] public float spreadDegrees = 0.5f;
        [Tooltip("Spread when firing from the hip, as a multiple of Spread Degrees (a shotgun may want less, a rifle more)")]
        [Min(1f)] public float hipSpreadMultiplier = 2.5f;

        [Header("Recoil (owner camera kick)")]
        [Tooltip("How far each shot kicks your aim up. Moves where the next shot goes. Separate from View: Kick, " +
                 "which only moves the held gun.")]
        [Unit("°")] public float recoilPitch = 1.5f;
        [Tooltip("Random left/right kick, up to this much either way. The held gun's Kick Yaw goes the same way.")]
        [Unit("°")] public float recoilYaw = 0.5f;
        [Tooltip("How fast your aim settles back after each kick (per second). Lower = it hangs up there longer, so the " +
                 "gun feels heavier and quick follow-ups climb; higher = snaps straight back. 0 = never: the kick stays " +
                 "until you pull it down. Pulling the mouse against it counts as settling, so it never pulls past where " +
                 "you've aimed.")]
        [Unit("/s")][Min(0f)] public float recoilReturnSpeed = 12f;

        [Header("Handling")]
        [Tooltip("Time to bring the gun up, and to put it away (a morph between forms is both). No firing or aiming meanwhile.")]
        [Unit("s")][Min(0f)] public float drawTime = 0.5f;

        [Header("Damage")]
        [Min(0f)] public float damage = 25f;
        [Tooltip("Hitscan max distance; also how far aiming looks")]
        [Unit("m")][Min(0.1f)] public float range = 100f;
        [Tooltip("Hitscan only. X = distance / range (0..1), Y = damage multiplier")]
        public AnimationCurve falloff = AnimationCurve.Constant(0f, 1f, 1f);

        [Header("Impact")]
        [Tooltip("Shove on props and vehicles it hits, per pellet or projectile, in N·s. " +
                 "Speed change = impulse / mass: 4 moves a 2 kg crate 2 m/s, a 450 kg wagon about 1 cm/s. " +
                 "Characters take Character Impulse instead; explosions use the Blast speeds below.")]
        [Unit("N·s")][Min(0f)] public float impactImpulse = 4f;
        [Tooltip("Stopping power: the shove on a character, per pellet or projectile, in N·s, falling off with range like " +
                 "damage. A character is about 70 kg: 70 N·s is 1 m/s, a stagger; 280 N·s at once (4 m/s) knocks them " +
                 "down (Knock Over Speed). Hits to the legs count more toward a knockdown, arms and head less.")]
        [Unit("N·s")][Min(0f)] public float characterImpulse = 20f;

        [Header("Force cone (hitscan and wave)")]
        [Tooltip("How far each shot's cone of force reaches (m). Everything in it is shoved away, hit by a pellet or not: " +
                 "characters (teammates too) stagger or go down, props, claimants and the vehicle are pushed for their mass. " +
                 "Hardest point-blank, nothing at the far end; walls shield. A Wave form's cone also does its Damage, " +
                 "falling off the same way (no hitbox multipliers, no friendly fire). 0 = no cone.")]
        [Unit("m")][Min(0f)] public float coneLength = 0f;
        [Tooltip("How wide the cone is, side to side, edge to edge (°).")]
        [Unit("°")][Range(1f, 120f)] public float coneAngle = 30f;
        [Tooltip("How tall the cone is, next to its width: 1 = round, 0.4 = 2.5 times as wide as it's tall.")]
        [Range(0.1f, 1f)] public float coneAspect = 1f;
        [Tooltip("Cone: how fast a person (70 kg) point-blank is shoved away (m/s). Over Knock Over Speed (4) they go down; " +
                 "a crate flies faster, up to Max Blast Speed; the vehicle barely moves.")]
        [Unit("m/s")][Min(0f)] public float coneSpeed = 7f;
        [Tooltip("Cone: extra upward speed for a person point-blank (m/s), so the shoved come off their feet.")]
        [Unit("m/s")][Min(0f)] public float coneLift = 1.5f;
        [Tooltip("Every character in the cone goes down (teammates too), wherever it catches them, thrown as hard as Cone " +
                 "Speed says: point-blank they fly, at the far end they just crumple. No flinch or stagger. Off = the cone " +
                 "shoves them like bullets do (flinch, stagger, down past Knock Over Speed).")]
        public bool coneKnocksDown;
        [Tooltip("How high a shot straight down throws the shooter (m): every shot kicks them back against it, on foot and in the air only. " +
                 "0 = no kick.")]
        [Unit("m")][Min(0f)] public float selfLaunchHeight = 0f;

        [Header("Wave look")]
        [Tooltip("Wave forms: the wave that sweeps out (a thick wedge the cone's shape) and the flash where it passes through " +
                 "surfaces: a material with the Hotshot/Concussion Wave shader.")]
        public Material waveMaterial;
        [Tooltip("Wave forms: the dust kicked up where the cone meets the ground or walls: a material with the Hotshot/Dust " +
                 "shader. Empty = no dust.")]
        public Material waveDustMaterial;
        [Tooltip("Wave forms: how much dust and grit, how big, how it moves.")]
        public WaveDust waveDust = new();
        [Tooltip("Wave forms: how long the front takes to reach the end of the cone (s).")]
        [Unit("s")][Min(0.02f)] public float waveSweepTime = 0.25f;

        [Header("Punch (owner camera, every shot)")]
        [Tooltip("How much the shooter's view widens at once as it fires (°), settling over Punch Time. 0 = none. " +
                 "Separate from recoil, which moves the aim.")]
        [Unit("°")][Min(0f)] public float punchFov = 0f;
        [Tooltip("How hard the shooter's view shakes as it fires (°), settling over Punch Time. 0 = none.")]
        [Unit("°")][Min(0f)] public float punchShake = 0f;
        [Tooltip("How long the punch takes to settle (s). Shorter = snappier.")]
        [Unit("s")][Min(0.01f)] public float punchTime = 0.2f;
        [Tooltip("How far one shot jolts the shooter's view up, at its peak, before it springs back: their head taking " +
                 "the shot. Doesn't move the aim (shots ignore it), unlike Recoil. Less when aiming (PlayerCamera's Jolt " +
                 "While Aiming). 0 = none.")]
        [Unit("°")][Min(0f)] public float joltPitch = 0f;
        [Tooltip("How far one shot jolts the view left or right, up to this much either way, the same way as Recoil Yaw. " +
                 "0 = none.")]
        [Unit("°")][Min(0f)] public float joltYaw = 0f;
        [Tooltip("How fast the jolt snaps back. Higher = a sharper tap; lower = a heavier shove.")]
        [Unit("Hz")][Range(0.5f, 20f)] public float joltFrequency = 8f;
        [Tooltip("How much the jolt rebounds as it settles. 1 = straight back; lower = it dips past rest and back.")]
        [Range(0.1f, 1f)] public float joltDamping = 0.5f;

        [Header("Projectile")]
        [Unit("m/s")][Min(0.1f)] public float projectileSpeed = 60f;
        [Tooltip("Multiplier on Physics.gravity. 0 = straight line")]
        public float gravityScale = 1f;
        [Tooltip("0 = raycast, > 0 = sphere cast")]
        [Unit("m")][Min(0f)] public float projectileRadius = 0.05f;
        [Unit("s")][Min(0.1f)] public float lifetime = 5f;
        [Tooltip("> 0 makes impacts explode, with damage falling off linearly to the edge")]
        [Unit("m")][Min(0f)] public float explosionRadius = 0f;
        [Tooltip("Explosions: how fast a person (70 kg) is thrown away from the centre (m/s), falling to 0 at the edge. " +
                 "Everything else gets the same push for its mass: lighter things fly faster, up to Max Blast Speed, the " +
                 "vehicle barely moves. Knocks characters down and tears claimants loose. 0 = nothing is thrown.")]
        [Unit("m/s")][Min(0f)] public float blastLaunchSpeed = 0f;
        [Tooltip("Explosions: extra upward speed for a person at the centre (m/s), falling off the same way, so the thrown fly up and out.")]
        [Unit("m/s")][Min(0f)] public float blastLift = 4f;
        [Tooltip("Explosions and force cones: the fastest anything is thrown (m/s), however light. Lower = crates fly less far.")]
        [Unit("m/s")][Min(0f)] public float maxBlastSpeed = 20f;
        [Tooltip("Projectiles: a networked prefab the server spawns where the projectile lands (a gravity well, a field), " +
                 "upright, a little off the surface. It must be in the NetworkManager's prefab list. Empty = nothing is left behind.")]
        public NetworkObject spawnOnImpact;
        [Tooltip("Spawn On Impact stands on the ground below where it lands (up to 10 m down), not on a wall, a vehicle or " +
                 "a claimant it hit. For things that rise from the ground (a zero-g field).")]
        public bool spawnOnGround;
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
                 "Everyone sees this pose, so make it what looks right from OUTSIDE: a shouldered gun's stock in the shoulder, sight a little " +
                 "below and right of the eye (~0.03, -0.04, 0.15); a compact one out at arm's length (~0, -0.05, 0.5). The camera slides by " +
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
        [Tooltip("How far one shot tips the held gun up, at its peak, before it springs back (scaled hip to aiming in " +
                 "CharacterWeaponPose). Seen by everyone, looks only: separate from Recoil, which kicks your aim. " +
                 "Quick shots add up.")]
        [FormerlySerializedAs("kickUp")]
        [Unit("°")] public float kickPitch = 4f;
        [Tooltip("How far one shot turns the held gun left or right, up to this much either way, at its peak. On your own " +
                 "screen it goes the same way as Recoil Yaw; others roll their own. 0 = straight up.")]
        [Unit("°")][Min(0f)] public float kickYaw = 0f;
        [Tooltip("How far one shot twists the held gun around the barrel, random either way, at its peak. A little " +
                 "makes it look held, not bolted on. 0 = none.")]
        [Unit("°")][Min(0f)] public float kickRoll = 0f;
        [Tooltip("How far one shot pushes the held gun back toward the shooter, at its peak. It springs back faster " +
                 "than the gun tips (CharacterWeaponPose's Back Speed-up), so it hits the shoulder before the muzzle rises.")]
        [Unit("m")][Min(0f)] public float kickBack = 0.03f;
        [Tooltip("How fast the kick snaps back to rest. Higher = crisper and lighter; lower = slower and heavier.")]
        [Unit("Hz")][Range(0.5f, 20f)] public float kickFrequency = 6f;
        [Tooltip("How much it rebounds as it settles. 1 = straight back, no rebound; lower = it swings past rest and " +
                 "back, more the lower it goes.")]
        [Range(0.1f, 1f)] public float kickDamping = 0.45f;

        [Header("FX (cosmetic, local only)")]
        public Tracer tracerPrefab;
        public GameObject muzzleFlashPrefab;
        public GameObject impactPrefab;

        [Header("Sound (cosmetic, local only)")]
        [Tooltip("Played on every machine once per shot (not per pellet).")]
        public SoundDef fireSound;
        [Tooltip("Played where each bullet or projectile hits a surface.")]
        public SoundDef impactSound;

        /// <summary>Blast speeds are written for something this heavy (kg): a person.</summary>
        private const float PersonMass = 70f;

        /// <summary>The push (N·s) a blast gives something of this mass. Away: flat, length 1. Scale: 1 at the centre, 0 at the edge.</summary>
        public Vector3 BlastImpulse(Vector3 away, float scale, float mass) =>
            Vector3.ClampMagnitude((away * blastLaunchSpeed + Vector3.up * blastLift) * (scale * PersonMass), maxBlastSpeed * mass);

        /// <summary>The push (N·s) a force cone gives something of this mass. Away: length 1. Scale: 1 point-blank, 0 at the end.</summary>
        public Vector3 ConeImpulse(Vector3 away, float scale, float mass) =>
            Vector3.ClampMagnitude((away * coneSpeed + Vector3.up * coneLift) * (scale * PersonMass), maxBlastSpeed * mass);

        public float DamageAt(float distance) => damage * falloff.Evaluate(Mathf.Clamp01(distance / range));

        private void OnValidate()
        {
            if (modelPrefab == null)
                Debug.LogWarning($"[WeaponDefinition] {name}: no Model Prefab, so it's invisible in the hands.", this);
            if (coneLength > 0f && kind == FireKind.Projectile)
                Debug.LogWarning($"[WeaponDefinition] {name}: has a Cone Length but fires projectiles; only hitscan and wave forms have a cone.", this);
            if (kind == FireKind.Wave && coneLength <= 0f)
                Debug.LogWarning($"[WeaponDefinition] {name}: is a Wave form with no Cone Length, so its shots do nothing.", this);
            if (kind == FireKind.Wave && waveDustMaterial == null)
                Debug.LogWarning($"[WeaponDefinition] {name}: is a Wave form with no Wave Dust Material, so it kicks up no dust. " +
                                 "Make one with the Hotshot/Dust shader.", this);
            if (kind == FireKind.Wave && waveMaterial == null)
                Debug.LogWarning($"[WeaponDefinition] {name}: is a Wave form with no Wave Material, so its shots are invisible. " +
                                 "Make one with the Hotshot/Concussion Wave shader.", this);
            if (kind == FireKind.Projectile && projectileVisual == null)
                Debug.LogWarning($"[WeaponDefinition] {name}: fires projectiles but has no Projectile Visual, so they're invisible.", this);
            if (fireSound == null)
                Debug.LogWarning($"[WeaponDefinition] {name}: no Fire Sound, so its shots are silent.", this);
            if (impactSound == null)
                Debug.LogWarning($"[WeaponDefinition] {name}: no Impact Sound, so its hits are silent.", this);
        }
    }
}