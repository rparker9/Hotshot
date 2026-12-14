using System;
using UnityEngine;
using UnityEngine.Serialization;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Everything that makes one claimant different from another: how it's built, how it moves and how it feels
    /// about things. Duplicate the asset to make a timid one, or a vicious one. Every machine has the same asset,
    /// so none of this is networked.
    ///
    /// Most of it can be changed while the game is running. Unity keeps changes made to an asset during Play.
    /// </summary>
    [CreateAssetMenu(menuName = "Hotshot/Claimant Profile")]
    public sealed class ClaimantProfile : ScriptableObject
    {
        [Tooltip("How it's made: its knot and its tentacles. Read when it spawns.")]
        public Build build = new();
        [Tooltip("How its tentacles take hold and pull. Read as it goes.")]
        public Tentacles tentacles = new();
        [Tooltip("How fast it goes, and what it stands on.")]
        public Running running = new();
        [Tooltip("Holding on to the truck, and working there.")]
        public Grip grip = new();
        [Tooltip("How it feels about things, and how quickly that changes.")]
        public Temperament temperament = new();
        [Tooltip("How it picks what to eat.")]
        public Appetite appetite = new();
        [Tooltip("How biomass becomes body: size, tentacles, health, speed.")]
        public Growth growth = new();
        [Tooltip("Who it goes after, and what it does to them.")]
        public People people = new();
        [Tooltip("What it takes to hurt it. Its total health is on the Health component.")]
        public Toughness toughness = new();

        [Serializable]
        public sealed class Build
        {
            public Material material;
            [Tooltip("How many tentacles it has at Grown At biomass (Growth). Bigger ones grow more, up to 16.")]
            [FormerlySerializedAs("arms")][Range(3, 16)] public int count = 10;
            [Tooltip("How long its tentacles are, on average.")]
            [FormerlySerializedAs("armLength")][Unit("m")][Min(0.5f)] public float length = 2.8f;
            [Tooltip("How different the tentacles are in length: each is up to this share either side of Length.")]
            [Range(0f, 0.6f)] public float uneven = 0.35f;
            [Tooltip("How thick a tentacle is at its root.")]
            [Unit("m")][Min(0.01f)] public float thickness = 0.12f;
            [Tooltip("The knot: the physics sphere it collides with (its lumps are only looks).")]
            [Unit("m")][Min(0.05f)] public float radius = 0.32f;
            [Unit("kg")][Min(1f)] public float mass = 60f;
            [Tooltip("How much the lumps of the knot trail behind its movement.")]
            [Range(0f, 1f)] public float looseness = 0.5f;
        }

        [Serializable]
        public sealed class Tentacles
        {
            [Tooltip("How hard one tentacle can pull, as a multiple of the whole creature's weight. Ten tentacles at 2.4 " +
                     "hold it on through hard braking; lower to let driving shake it off.")]
            [Min(0f)] public float strength = 2.4f;
            [Tooltip("How fast a useful tentacle reels in, on top of keeping up with how fast it's already closing in.")]
            [Unit("m/s")][Min(0f)] public float reelSpeed = 14f;
            [Tooltip("How far a rope stretches before it pulls as hard as it can. Higher = softer, gooier ropes that sag and " +
                     "stretch; lower = stiff ropes that snap it about.")]
            [Unit("m")][Range(0.05f, 1f)] public float give = 0.35f;
            [Tooltip("How much each rope resists bouncing. 1 = no bounce; below 1 they twang; above 1 they feel like syrup.")]
            [Range(0.2f, 2f)] public float ropeDamping = 1f;
            [Tooltip("The most all its ropes together can pull it, as a multiple of its weight. Without this, every holding " +
                     "tentacle adds up: ten of them flung it like a slingshot. Keep above ~1.5 so it can still hold on through hard braking.")]
            [Min(0.5f)] public float mostPull = 2.5f;
            [Tooltip("How quickly its holds kill motion it doesn't want: swinging sideways, overshooting, and (near its goal) " +
                     "coming in too fast. Never slows it heading for its goal. 0 = swings like a pendulum; 2 = a wobble or two; " +
                     "6 = stops dead.")]
            [Unit("1/s")][Range(0f, 10f)] public float settle = 2f;
            [Tooltip("Stuck, how much its ropes pump (shorter as it sweeps past, longer at the ends of its swing).")]
            [Range(0f, 0.4f)] public float pump = 0.15f;
            [Tooltip("How fast a tentacle strikes at a new hold, on top of how fast it's moving past it.")]
            [Unit("m/s")][Min(0.5f)] public float strikeSpeed = 14f;
            [Tooltip("Tentacles reaching for new holds at once while it has a steady hold.")]
            [Range(1, 8)] public int reachingAtOnce = 3;
        }

        [Serializable]
        public sealed class Running
        {
            [Tooltip("What counts as ground under it (for being on the ground, and where dead tentacles lie). Leave vehicles out.")]
            public LayerMask ground = 1;
            [Tooltip("Its top speed when it isn't in a hurry: its tentacles won't reel it toward a hold faster than this.")]
            [Unit("m/s")][Min(1f)] public float calmSpeed = 24f;
            [Tooltip("Its top speed when it's desperate.")]
            [Unit("m/s")][Min(1f)] public float desperateSpeed = 34f;
            [Tooltip("How much slower it is when it's nearly dead. 0.4 = 40% slower. Lost arms and lost health count equally.")]
            [Range(0f, 1f)] public float slowedByWounds = 0.4f;
        }

        [Serializable]
        public sealed class Grip
        {
            [Tooltip("What one hand can comfortably hold against. Higher = needs fewer hands on the truck, and is harder to shake.")]
            [Unit("m/s²")][Min(0.1f)] public float handStrength = 4f;
            [Tooltip("Extra hands it keeps on the truck when it isn't in a hurry.")]
            [Range(0, 5)] public int caution = 2;
            [Tooltip("After being thrown off, it keeps this many extra hands on, however hungry it is: one more per fall, up to this.")]
            [Range(0, 3)] public int mostLessons = 2;
            [Tooltip("How quickly a rough ride is forgotten. Lower = stays clinging for longer after a swerve.")]
            [Unit("m/s²/s")][Min(0f)] public float nerve = 6f;
        }

        [Serializable]
        public sealed class Temperament
        {
            [Tooltip("How often it reconsiders. Slower = easier to surprise.")]
            [Unit("s")][Min(0.05f)] public float reactionTime = 0.3f;
            [Tooltip("How fast its hunger grows. Twice this while the truck is getting away.")]
            [Min(0f)][FormerlySerializedAs("urgencyPerSecond")] public float hungerPerSecond = 0.02f;
            [Tooltip("How much hungrier it gets each time it's thrown off, or gives up on someone.")]
            [Min(0f)][FormerlySerializedAs("urgencyPerFailure")] public float hungerPerFailure = 0.25f;
            [Tooltip("How much losing health frightens it. 4 = losing a quarter of its health at once is enough to terrify it.")]
            [Min(0f)] public float fearfulness = 4f;
            [Tooltip("How long a full fright takes to wear off.")]
            [Unit("s")][Min(0.1f)] public float calmDownTime = 7f;
            [Tooltip("How much hunger a full fright takes away.")]
            [Range(0f, 1f)] public float calmedByFright = 0.5f;
        }

        [Serializable]
        public sealed class People
        {
            [Tooltip("How much damage from one person makes it go after them.")]
            [Min(1f)] public float annoyingDamage = 150f;
            [Tooltip("Standing closer to it than this annoys it, while it's on the truck.")]
            [Unit("m")][Min(0f)] public float tooClose = 2.5f;
            [Tooltip("How long someone can stand that close before it goes after them.")]
            [Unit("s")][Min(0.1f)] public float tooLong = 8f;
            [Tooltip("How long it takes to get over being completely annoyed.")]
            [Unit("s")][Min(0.1f)] public float forgiveTime = 40f;
            [Tooltip("How much it blames the driver each time the truck throws it off. Over 1 = once is enough to come back for them.")]
            [Range(0f, 2f)] public float blamePerThrow = 1.25f;
            [Tooltip("How long it remembers who to blame.")]
            [Unit("s")][Min(1f)] public float rememberTime = 180f;
            [Tooltip("How long one hand has to hold someone before it throws them. Two hands take half as long.")]
            [Unit("s")][Min(0f)] public float grabTime = 0.8f;
            [Tooltip("How long it tries before it cuts its losses.")]
            [Unit("s")][Min(1f)] public float giveUpAfter = 12f;
            [Unit("m/s")][Min(0f)] public float throwUp = 7f;
            [Unit("m/s")][Min(0f)] public float throwOut = 6f;
        }

        [Serializable]
        public sealed class Appetite
        {
            [Tooltip("How much distance puts it off: food this far away counts half as much as food right here.")]
            [Unit("m")][Min(1f)] public float distanceScale = 25f;
            [Tooltip("How much better other food has to look before it changes its mind. 1.3 = 30% better.")]
            [Range(1f, 3f)] public float switchMargin = 1.3f;
            [Tooltip("Biomass it starts with. 20 is the size it's built at.")]
            [Min(1f)] public float startBiomass = 20f;
            [Tooltip("Tentacles it puts on food at once; the rest keep it moving.")]
            [Range(1, 6)] public int eatingArms = 3;
            [Tooltip("How far from food it stops to grab it, as a share of its average tentacle length. Lower = it walks " +
                     "closer before grabbing (shorter drag); 1 = it grabs at full stretch.")]
            [Range(0.2f, 1f)] public float grabFrom = 0.65f;
            [Tooltip("The most its eating tentacles pull with, in total. The food feels it at its center and drags its limbs " +
                     "behind; the claimant feels it back, so heavy food anchors it. A 70 kg body moves at about this ÷ 70 m/s².")]
            [Unit("N")][Min(10f)] public float dragForce = 900f;
            [Tooltip("Food this close to its knot is close enough to absorb (at scale 1; bigger ones reach further).")]
            [Unit("m")][Min(0.1f)] public float absorbDistance = 0.9f;
            [Tooltip("How fast it absorbs food at scale 1. Bigger ones eat faster: × scale².")]
            [Unit("biomass/s")][Min(0.1f)] public float eatRate = 3f;
            [Tooltip("How much biomass makes a full meal: eating this much takes its hunger from 1 to 0.")]
            [Min(1f)] public float fullMeal = 30f;
            [Tooltip("How fast it can move while absorbing, next to its usual speed.")]
            [Range(0.05f, 1f)] public float speedWhileEating = 0.3f;
        }

        /// <summary>
        /// Biomass is the one currency (claude/claimant-behavior.md). Every machine works the body out from it, so only
        /// biomass is synced. Scale is the cube root of biomass ÷ Grown At: twice the biomass is 26% bigger.
        /// Everything in Build is its size at scale 1.
        /// </summary>
        [Serializable]
        public sealed class Growth
        {
            [Tooltip("The biomass at which it's exactly the size in Build (scale 1).")]
            [Min(1f)] public float grownAt = 20f;
            [Tooltip("It never gets bigger than this. About 107 keeps it no bigger than the truck.")]
            [Min(1f)] public float mostBiomass = 107f;
            [Tooltip("It never gets smaller than this, however much it loses.")]
            [Min(0.5f)] public float leastBiomass = 3f;
            [Tooltip("Fewest tentacles it grows, however small it is.")]
            [Range(3, 16)] public int fewestTentacles = 4;
            [Tooltip("Health per unit of biomass. 50 × 20 = 1000, the old fixed health.")]
            [Min(0.1f)] public float healthPerBiomass = 50f;
            [Tooltip("How long a tentacle takes to grow back (or out, as it gets bigger).")]
            [Unit("s")][Min(0.1f)] public float regrowTime = 3f;
            [Tooltip("Share of its biomass a severed tentacle takes with it, out of all its tentacles' shares. 1 = a tenth " +
                     "of its biomass with ten tentacles. Shot up, it gets smaller and hungrier.")]
            [Range(0f, 2f)] public float severLoss = 1f;
            [Tooltip("How much faster bigger ones run: speed × (1 − this + this × scale), so 0.5 is the run lab's 14 + 14 × scale.")]
            [Range(0f, 1f)] public float speedWithSize = 0.5f;

            /// <summary>How big it is next to its Build size.</summary>
            public float Scale(float biomass) => Mathf.Pow(Mathf.Max(biomass, 0.01f) / grownAt, 1f / 3f);

            /// <summary>How many tentacles this much biomass grows: Build's count at scale 1, along 2 + (count − 2) × scale.</summary>
            public int Tentacles(float biomass, int countAtScale1) =>
                Mathf.Clamp(Mathf.RoundToInt(2f + (countAtScale1 - 2) * Scale(biomass)), fewestTentacles, ClaimantJobs.Most);
        }

        [Serializable]
        public sealed class Toughness
        {
            [Tooltip("How much damage one arm takes before it comes off.")]
            [Min(1f)] public float armHealth = 120f;
            [Tooltip("Extra damage to its total health when an arm comes off.")]
            [Min(0f)] public float severCost = 60f;
            [Tooltip("How much damage to one arm makes it lose its grip.")]
            [Min(1f)] public float slipDamage = 60f;
            [Tooltip("Below this share of its health it gives up and flees for good.")]
            [Range(0f, 1f)] public float fleeBelow = 0.25f;
        }
    }
}
