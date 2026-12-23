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
    /// holding, sway, kick, fx, sound. What one shot is, and the settings only that kind of shot has, is its shot type
    /// (Combat/Shots: HitscanShot, ProjectileShot, WaveShot, ArcShot), picked per asset.
    /// </summary>
    [CreateAssetMenu(menuName = "Hotshot/Weapon Definition")]
    public sealed class WeaponDefinition : ScriptableObject
    {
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

        [Tooltip("What a shot is: Hitscan (instant rays), Projectile (flown, can explode or leave something behind), " +
                 "Wave (the cone is the shot), Arc (lightning that jumps between bodies), Heat (a beam that makes things explode) , Havoc (a core that throws everything it passes) or Zero-G (an orb that carries things off). Pick it from the dropdown; each has its own settings below it. Picking " +
                 "another starts it from its defaults (Undo brings the old one back).")]
        [SerializeReference, PickType] public ShotType shot = new HitscanShot();

        [Tooltip("How high a shot straight down throws the shooter (m): every shot kicks them back against it, on foot and in the air only. " +
                 "0 = no kick.")]
        [Unit("m")][Min(0f)] public float selfLaunchHeight = 0f;

        private void OnValidate()
        {
            if (modelPrefab == null)
                Debug.LogWarning($"[WeaponDefinition] {name}: no Model Prefab, so it's invisible in the hands.", this);
            if (shot == null)
                Debug.LogError($"[WeaponDefinition] {name}: no Shot, so it can't fire. Pick a shot type (Hitscan, Projectile, Wave, Arc, Heat, Havoc, Zero-G) in its Shot dropdown.", this);
            else
                shot.Validate(this);
            if (firing.burstCount > 1 && firing.BurstSpan >= firing.interval)
                Debug.LogWarning($"[WeaponDefinition] {name}: its burst ({firing.burstCount} rounds, {firing.BurstSpan:0.##} s) " +
                                 $"doesn't fit inside Firing > Interval ({firing.interval:0.##} s). Raise Interval or lower " +
                                 "Burst Count / Burst Interval, or the server will refuse rounds.", this);
            if (firing.Charges && (firing.automatic || firing.burstCount > 1 || firing.SpinsUp))
                Debug.LogWarning($"[WeaponDefinition] {name}: it charges (Firing > Charge Time), so Automatic, Burst Count and Spin Up " +
                                 "do nothing. Turn them off.", this);
            if (firing.Charges && shot != null && !shot.CanOverload)
                Debug.LogWarning($"[WeaponDefinition] {name}: it charges, but its Shot does nothing with the charge (a Havoc shot does).", this);
            if (firing.Charges && fx.charge == null)
                Debug.LogWarning($"[WeaponDefinition] {name}: it charges, but has no Fx > Charge, so nobody sees it.", this);
            if (sound.fire == null && sound.loop == null)
                Debug.LogWarning($"[WeaponDefinition] {name}: no Fire Sound or Loop, so its shots are silent.", this);
            if (sound.impact == null)
                Debug.LogWarning($"[WeaponDefinition] {name}: no Impact Sound, so its hits are silent.", this);
        }
    }
}
