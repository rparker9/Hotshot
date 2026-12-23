using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// The rules every body's Elements share: how long things last, how far electricity jumps, and the effects they show.
    /// One asset (Data/World/Elements), on every Elements.
    /// </summary>
    [CreateAssetMenu(menuName = "Hotshot/World/Element Settings")]
    public sealed class ElementSettings : ScriptableObject
    {
        [Header("Wet")]
        [Tooltip("How long something stays wet once it's out of the water. Higher = conducts for longer.")]
        [Unit("s")][Min(0.5f)] public float wetTime = 10f;

        [Header("Electricity")]
        [Tooltip("How long a full charge stuns. Higher = helpless for longer.")]
        [Unit("s")][Min(0.1f)] public float shockTime = 1.5f;
        [Tooltip("After a stun, how long it can't be charged again. Higher = more of a chance to fight back.")]
        [Unit("s")][Min(0f)] public float shockRest = 3f;
        [Tooltip("How much charge drains away each second. Higher = it takes a faster gun to stun.")]
        [Min(0f)] public float chargeDrain = 20f;
        [Tooltip("How far an arc jumps to something ordinary. Higher = longer chains.")]
        [Unit("m")][Min(0.1f)] public float arcReach = 5f;
        [Tooltip("How far an arc jumps to something metal or wet. It also prefers them: against Arc Reach, they count as that much nearer.")]
        [Unit("m")][Min(0.1f)] public float conductorReach = 10f;

        [Header("Fire")]
        [Tooltip("How long something burns.")]
        [Unit("s")][Min(0.5f)] public float burnTime = 6f;
        [Tooltip("Damage a second to something burning. Over Burn Time, 5 is about 30.")]
        [Min(0f)] public float burnDamage = 5f;
        [Tooltip("After burning, how long before it can catch again. Higher = more of a chance to get clear.")]
        [Unit("s")][Min(0f)] public float burnRest = 3f;
        [Tooltip("The same for flammable things: they're charred. Keep it well above Burn Time, or a pile of crates relights itself for ever.")]
        [Unit("s")][Min(0f)] public float charredRest = 30f;
        [Tooltip("How much heat drains away each second. Higher = it takes a closer, longer fire to light something.")]
        [Min(0f)] public float heatDrain = 20f;
        [Tooltip("How near a burning body has to be to heat another.")]
        [Unit("m")][Min(0.1f)] public float spreadReach = 2f;
        [Tooltip("Heat a second it gives them. A person (100) next to it, at 40 less the drain, catches in 5 s; a wooden box (30) in 1.5.")]
        [Min(0f)] public float spreadHeat = 40f;
        [Tooltip("Damage per heat to metal, which never burns. 0.02 = a fire under the truck does about 1 a second.")]
        [Min(0f)] public float scorch = 0.02f;

        [Header("Fires on the ground")]
        [Tooltip("How long one lasts.")]
        [Unit("s")][Min(0.5f)] public float groundFireTime = 5f;
        [Tooltip("How far from its middle it heats things.")]
        [Unit("m")][Min(0.1f)] public float groundFireRadius = 0.8f;
        [Tooltip("Heat a second to what stands in it. A person (100), at 60 less the drain, catches in 2.5 s.")]
        [Min(0f)] public float groundFireHeat = 60f;
        [Tooltip("How far a burning body moves before it leaves another. Lower = a more solid trail.")]
        [Unit("m")][Min(0.2f)] public float groundFireGap = 1.2f;
        [Tooltip("The most in the world at once; past it the oldest goes out.")]
        [Min(1)] public int maxGroundFires = 40;

        [Header("Ice")]
        [Tooltip("How long something stays frozen solid (or a vehicle's tyres iced).")]
        [Unit("s")][Min(0.5f)] public float freezeTime = 4f;
        [Tooltip("After thawing, how long before it can freeze again. Higher = more of a chance to fight back.")]
        [Unit("s")][Min(0f)] public float freezeRest = 3f;
        [Tooltip("How much cold drains away each second. Higher = it takes a faster gun to freeze something.")]
        [Min(0f)] public float coldDrain = 20f;
        [Tooltip("How many times the cold wet things take. 2 = they freeze twice as fast.")]
        [Min(1f)] public float wetCold = 2f;
        [Tooltip("Seconds of ice melted per heat. 0.05 = a fire on the ground (60 a second) thaws something in about 1 s.")]
        [Min(0f)] public float thawByHeat = 0.05f;
        [Tooltip("How many times the damage something frozen takes.")]
        [Min(1f)] public float brittle = 2f;

        [Header("Looks")]
        [Tooltip("The lightning between two bodies, and the small ones crawling over something shocked.")]
        public ArcBolt arc;
        [Tooltip("Played where an arc lands.")]
        public GameObject zap;
        [Tooltip("The drops falling off something wet (Hotshot/Puff).")]
        public Material dripMaterial;
        [Tooltip("Drops a second while soaked; fewer as it dries.")]
        [Min(0f)] public float dripsPerSecond = 14f;
        [Tooltip("How shiny wet things are: the Smoothness of materials that have one.")]
        [Range(0f, 1f)] public float wetSmoothness = 0.9f;
        [Tooltip("Small arcs a second crawling over something shocked.")]
        [Min(0f)] public float crawlsPerSecond = 14f;

        [Tooltip("The flames on something burning.")]
        public Flames burning;
        [Tooltip("A fire on the ground.")]
        public GroundFire groundFire;
        [Tooltip("Played as water puts something out.")]
        public GameObject steam;

        [Tooltip("The frosty shell over something frozen (Hotshot/Frost).")]
        public Material frost;
        [Tooltip("One icicle, growing along +Z: 1 long, 1 in radius (each is scaled).")]
        public Mesh icicle;
        [Tooltip("The icicles, and the shards in the bursts. Tick Enable GPU Instancing on it.")]
        public Material ice;
        [Tooltip("Icicles on something the size of a person. Higher = more iced up.")]
        [Min(0f)] public float icicles = 80f;
        [Tooltip("Shortest and longest icicle on something the size of a person; most are nearer the shortest.")]
        [Unit("m")] public Vector2 icicleLength = new(0.12f, 0.6f);
        [Tooltip("The cold mist sinking off it (Hotshot/Puff).")]
        public Material mist;
        [Tooltip("Puffs of it a second.")]
        [Min(0f)] public float mistPerSecond = 10f;
        [Tooltip("Played as something thaws.")]
        public GameObject thaw;
        [Tooltip("Played when a hit kills something frozen.")]
        public GameObject shatter;

        private void OnValidate()
        {
            if (frost == null) Debug.LogWarning($"[ElementSettings] {name}: no Frost, so frozen things aren't frosted over. Assign Materials/Frost.", this);
            if (icicle == null) Debug.LogWarning($"[ElementSettings] {name}: no Icicle, so none grow on frozen things. Assign Data/World/Icicle.", this);
            if (ice == null) Debug.LogWarning($"[ElementSettings] {name}: no Ice, so no icicles grow on frozen things. Assign Materials/Ice.", this);
            else if (!ice.enableInstancing) Debug.LogWarning($"[ElementSettings] {name}: Ice ({ice.name}) has Enable GPU Instancing off, so no icicles grow on frozen things. Tick it on the material.", this);
            if (mist == null) Debug.LogWarning($"[ElementSettings] {name}: no Mist, so none comes off frozen things. Assign Materials/Frost Mist.", this);
            if (thaw == null) Debug.LogWarning($"[ElementSettings] {name}: no Thaw, so nothing shows as ice breaks up. Assign Prefabs/FX_Ice Thaw.", this);
            if (shatter == null) Debug.LogWarning($"[ElementSettings] {name}: no Shatter, so frozen things don't burst when killed. Assign Prefabs/FX_Ice Shatter.", this);
            if (burning == null) Debug.LogWarning($"[ElementSettings] {name}: no Burning, so nothing shows on things that burn. Assign Prefabs/FX_Burning.", this);
            if (groundFire == null) Debug.LogWarning($"[ElementSettings] {name}: no Ground Fire, so fires on the ground are invisible. Assign Prefabs/FX_Ground Fire.", this);
            if (steam == null) Debug.LogWarning($"[ElementSettings] {name}: no Steam, so nothing shows as water puts a fire out. Assign Prefabs/FX_Steam.", this);
            if (arc == null) Debug.LogWarning($"[ElementSettings] {name}: no Arc, so lightning is invisible. Assign Prefabs/FX_Arc.", this);
            if (zap == null) Debug.LogWarning($"[ElementSettings] {name}: no Zap, so nothing shows where lightning lands. Assign Prefabs/Weapons/FX_Impact Hornet.", this);
            if (dripMaterial == null) Debug.LogWarning($"[ElementSettings] {name}: no Drip Material, so wet things don't drip. Assign Materials/Water Drip.", this);
        }
    }
}
