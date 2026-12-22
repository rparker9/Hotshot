using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// Static data for one weapon: one form of a mod gun family (ModGun). Every machine has the same asset, so none
    /// of this is networked. Its name is what the HUD shows. No magazine and no reloading: each shot takes a
    /// round straight from its family's pool.
    ///
    /// What every gun has is grouped, one class each in WeaponSettings/: firing, handling, damage, recoil, punch,
    /// holding, sway, kick, fx, sound. What only some kinds of shot use (pellets, impact, cone, wave, projectile) is
    /// still flat below, until it moves into shot types and impact effects.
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

        [Tooltip("Gun prefab with WeaponModel on its root (root = the handle, +Z down the barrel). Its Muzzle, " +
                 "Sight and Left Hand Grip points live on the prefab. Spawned in the body's right hand.")]
        public WeaponModel modelPrefab;

        [Tooltip("When it fires: how often, automatic or not.")]
        public FiringSettings firing = new();
        [Tooltip("Bringing it up and aiming it: draw time, aim time, zoom.")]
        public HandlingSettings handling = new();
        [Tooltip("How much a shot hurts, how far it reaches, and how that falls off.")]
        public DamageSettings damage = new();
        [Tooltip("How each shot kicks your aim (owner only). Balance: it moves where the next shot goes.")]
        public RecoilSettings recoil = new();
        [Tooltip("Your camera on each shot (owner only, first person): punch (FOV and shake) and jolt. Never moves the aim.")]
        public PunchSettings punch = new();
        [Tooltip("Where the gun sits in the hands, at the hip and aimed (every body).")]
        public HoldingSettings holding = new();
        [Tooltip("The held gun lagging behind your turns (every body, looks only).")]
        public SwaySettings sway = new();
        [Tooltip("The held gun's kick on each shot (every body, looks only).")]
        public KickSettings kick = new();
        [Tooltip("Tracer, muzzle flash, impact (every machine, cosmetic).")]
        public FxSettings fx = new();
        [Tooltip("Fire and impact sounds (every machine, cosmetic).")]
        public SoundSettings sound = new();

        [Header("Shot")]
        public FireKind kind = FireKind.Hitscan;
        [Tooltip("Rays or projectiles per trigger pull (shotgun > 1)")]
        [Min(1)] public int pelletsPerShot = 1;
        [Tooltip("Half-angle of the spread cone, aimed down sights")]
        [Unit("°")][Min(0f)] public float spreadDegrees = 0.5f;
        [Tooltip("Spread when firing from the hip, as a multiple of Spread Degrees (a shotgun may want less, a rifle more)")]
        [Min(1f)] public float hipSpreadMultiplier = 2.5f;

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

        /// <summary>Blast speeds are written for something this heavy (kg): a person.</summary>
        private const float PersonMass = 70f;

        /// <summary>The push (N·s) a blast gives something of this mass. Away: flat, length 1. Scale: 1 at the centre, 0 at the edge.</summary>
        public Vector3 BlastImpulse(Vector3 away, float scale, float mass) =>
            Vector3.ClampMagnitude((away * blastLaunchSpeed + Vector3.up * blastLift) * (scale * PersonMass), maxBlastSpeed * mass);

        /// <summary>The push (N·s) a force cone gives something of this mass. Away: length 1. Scale: 1 point-blank, 0 at the end.</summary>
        public Vector3 ConeImpulse(Vector3 away, float scale, float mass) =>
            Vector3.ClampMagnitude((away * coneSpeed + Vector3.up * coneLift) * (scale * PersonMass), maxBlastSpeed * mass);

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
            if (sound.fire == null)
                Debug.LogWarning($"[WeaponDefinition] {name}: no Fire Sound, so its shots are silent.", this);
            if (sound.impact == null)
                Debug.LogWarning($"[WeaponDefinition] {name}: no Impact Sound, so its hits are silent.", this);
        }
    }
}
