using UnityEngine;
using Hotshot.Audio;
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

        [Header("Going critical")]
        [Tooltip("Seconds of beam before a wooden box (10 kg) explodes. Higher = everything takes longer.")]
        [Unit("s")][Min(0.1f)] public float criticalTime = 1.2f;
        [Tooltip("How much longer heavier things take. 0 = the same for all; 0.4 = ten times the weight takes 2.5 times as long.")]
        [Range(0f, 1f)] public float criticalGrowth = 0.4f;
        [Tooltip("The longest anything takes, however heavy (the truck).")]
        [Unit("s")][Min(0.1f)] public float criticalLongest = 4f;
        [Tooltip("How many times longer players take. Higher = more time to break out of the beam.")]
        [Min(1f)] public float playerCritical = 2f;
        [Tooltip("How long after the beam leaves it before it starts to cool.")]
        [Unit("s")][Min(0f)] public float coolDelay = 0.5f;
        [Tooltip("How long it takes to cool from white-hot to cold. Higher = more time to throw it or line up the next.")]
        [Unit("s")][Min(0.1f)] public float coolTime = 8f;
        [Tooltip("How far along any hit sets it off. Lower = hot things can be shot sooner.")]
        [Range(0.05f, 1f)] public float unstable = 0.6f;
        [Tooltip("The moment between the hit and the explosion. Higher = stacks go off more slowly, one after another.")]
        [Unit("s")][Min(0f)] public float criticalFuse = 0.12f;
        [Tooltip("How long the living and vehicles can't be superheated after going off.")]
        [Unit("s")][Min(0f)] public float criticalRest = 2f;
        [Tooltip("How far a wooden box's explosion reaches.")]
        [Unit("m")][Min(0.1f)] public float criticalRadius = 3f;
        [Tooltip("Damage in the middle of a wooden box's explosion, falling to nothing at the edge.")]
        [Min(0f)] public float criticalDamage = 60f;
        [Tooltip("How much bigger heavier things blow (reach and damage). 0.15 = ten times the weight is 1.4 times as big.")]
        [Range(0f, 1f)] public float blastGrowth = 0.15f;
        [Tooltip("How fast it throws a person in the middle.")]
        [Unit("m/s")][Min(0f)] public float criticalLaunch = 10f;
        [Tooltip("The same, upward.")]
        [Unit("m/s")][Min(0f)] public float criticalLift = 5f;
        [Tooltip("Share of its full health something living loses by exploding itself. Burning on the way comes on top.")]
        [Range(0f, 1f)] public float criticalShare = 0.4f;
        [Tooltip("Seconds of beam the explosion gives what's right beside it, less further off. Higher = longer chain reactions.")]
        [Unit("s")][Min(0f)] public float chainHeat = 1.5f;
        [Tooltip("Damage to a vehicle each time it turns the heat into a burst of boost.")]
        [Min(0f)] public float overchargeDamage = 40f;
        [Tooltip("How much of the beam gets through while something is wet.")]
        [Range(0f, 1f)] public float wetSuperheat = 0.4f;
        [Tooltip("Seconds of wetness each second of beam boils off.")]
        [Min(0f)] public float boilOff = 8f;
        [Tooltip("Seconds of ice each second of beam melts.")]
        [Min(0f)] public float superheatThaw = 5f;

        [Header("Havoc")]
        [Tooltip("How hard things fall while their gravity is wild (ordinary gravity is 9.8). Higher = sharper turns and harder crashes. " +
                 "Much above 50, a turn alone can hurt people.")]
        [Unit("m/s²")][Min(0f)] public float havocPull = 35f;
        [Tooltip("The fastest havoc makes anything go. Higher = harder crashes: people are hurt above 9.")]
        [Unit("m/s")][Min(0f)] public float havocSpeed = 12f;
        [Tooltip("The speed things are snatched off the ground at as it starts.")]
        [Unit("m/s")][Min(0f)] public float havocSnap = 6f;
        [Tooltip("Shortest and longest time before gravity turns another way. Lower = more frantic, but less time to pick up speed.")]
        [Unit("s")] public Vector2 havocTurn = new(0.25f, 0.55f);
        [Tooltip("How fast things tumble, changed at each turn.")]
        [Unit("rad/s")][Min(0f)] public float havocSpin = 4f;
        [Tooltip("How near other things have to be for one to be thrown at them.")]
        [Unit("m")][Min(0f)] public float havocReach = 8f;
        [Tooltip("How long they stay helpless once it ends, as they drop.")]
        [Unit("s")][Min(0.05f)] public float havocStunAfter = 0.5f;
        [Tooltip("Speed lost at once below which a crash doesn't hurt a claimant. People and vehicles have their own crash damage.")]
        [Unit("m/s")][Min(0f)] public float crashStart = 4f;
        [Tooltip("Damage per m/s above that. At 15, stopping dead from 12 m/s does 120.")]
        [Min(0f)] public float crashDamage = 15f;
        [Tooltip("How hard a vehicle is shoved sideways. Its tyres hold up to about 10; higher = it skids more, and may tip.")]
        [Unit("m/s²")][Min(0f)] public float havocShove = 14f;
        [Tooltip("How sharply a vehicle is twisted round at each turn, at most.")]
        [Unit("rad/s")][Min(0f)] public float havocTwist = 0.6f;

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

        [Tooltip("The dark lightning on something in havoc: crawling over it, and cracking as it turns (Prefabs/FX_Arc Dark).")]
        public ArcBolt havocArc;
        [Tooltip("Small dark arcs a second crawling over something in havoc.")]
        [Min(0f)] public float havocCrawls = 18f;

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

        [Tooltip("The glow over something superheated (Hotshot/Superheat).")]
        public Material superheat;
        [Tooltip("The explosion as it goes critical, drawn for a 3.5 m blast. Every system's Scaling Mode must be Hierarchy.")]
        public GameObject criticalBlast;
        [Tooltip("Played with the explosion.")]
        public SoundDef criticalSound;
        [Tooltip("The roar as it heats up: a clip that loops cleanly. It gets louder and less muffled with the heat.")]
        public SoundDef roar;

        private void OnValidate()
        {
            if (superheat == null) Debug.LogWarning($"[ElementSettings] {name}: no Superheat, so things don't glow as they go critical. Assign Materials/Superheat.", this);
            if (criticalBlast == null) Debug.LogWarning($"[ElementSettings] {name}: no Critical Blast, so nothing shows as something goes critical. Assign Prefabs/Weapons/FX_Critical.", this);
            if (criticalSound == null) Debug.LogWarning($"[ElementSettings] {name}: no Critical Sound, so going critical is silent. Assign a Sound.", this);
            if (roar == null) Debug.LogWarning($"[ElementSettings] {name}: no Roar, so nothing is heard as things heat up. Assign a Sound.", this);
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
            if (havocArc == null) Debug.LogWarning($"[ElementSettings] {name}: no Havoc Arc, so nothing shows on things in havoc. Assign Prefabs/FX_Arc Dark.", this);
            if (arc == null) Debug.LogWarning($"[ElementSettings] {name}: no Arc, so lightning is invisible. Assign Prefabs/FX_Arc.", this);
            if (zap == null) Debug.LogWarning($"[ElementSettings] {name}: no Zap, so nothing shows where lightning lands. Assign Prefabs/Weapons/FX_Impact Hornet.", this);
            if (dripMaterial == null) Debug.LogWarning($"[ElementSettings] {name}: no Drip Material, so wet things don't drip. Assign Materials/Water Drip.", this);
        }
    }
}
