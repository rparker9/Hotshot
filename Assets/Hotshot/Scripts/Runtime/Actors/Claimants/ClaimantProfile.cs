using System;
using UnityEngine;
using UnityEngine.Serialization;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Everything that makes one kind of claimant different from another. Duplicate the asset to make a timid one, or a
    /// vicious one. Every machine has the same asset, so none of this is networked.
    ///
    /// Sections, in the order you'll reach for them:
    ///   Body      its size and shape at its base size (Growth scales all of it with biomass)
    ///   Growth    how biomass becomes body: how big, how many tentacles, health, regrowing
    ///   Movement  top speeds, and the rope physics its tentacles move it with
    ///   Clinging  holding on to the truck
    ///   Eating    picking food, grabbing it, dragging it in, absorbing it
    ///   Mood      its personality (intelligence, aggression), hunger and fear, and when it flees
    ///   Grudges   who it goes after, and throwing them off the truck
    ///   Wounds    what it takes to hurt it, and to cut a tentacle off
    ///
    /// Almost all of it can be changed while the game is running (Body's shape is read when it spawns). Unity keeps
    /// changes made to an asset during Play.
    /// </summary>
    [CreateAssetMenu(menuName = "Hotshot/Claimant Profile")]
    public sealed class ClaimantProfile : ScriptableObject
    {
        [Tooltip("Its size and shape at its base size (Growth > Biomass At Base Size). Growth scales all of it.")]
        public Body body = new();
        [Tooltip("How biomass becomes body: how big it is, how many tentacles, its health, and regrowing cut-off tentacles.")]
        public Growth growth = new();
        [Tooltip("Its top speeds, and the rope physics its tentacles move it with.")]
        public Movement movement = new();
        [Tooltip("Holding on to the truck: how many tentacles it keeps on, and how they tire.")]
        public Clinging clinging = new();
        [Tooltip("Picking food, grabbing it, dragging it in and absorbing it.")]
        public Eating eating = new();
        [Tooltip("Its personality (intelligence, aggression), hunger and fear, and when fear makes it flee.")]
        public Mood mood = new();
        [Tooltip("Who it goes after (people who shoot or crowd it), and throwing them off the truck.")]
        public Grudges grudges = new();
        [Tooltip("What it takes to hurt it and to cut a tentacle off. Its total health is Growth > Health Per Biomass.")]
        public Wounds wounds = new();

        // ============================================================

        [Serializable]
        public sealed class Body
        {
            [Tooltip("What its knot and tentacles are drawn with.")]
            public Material material;

            [Header("Knot (the round core)")]
            [Tooltip("Radius of the knot's physics sphere at base size. Its lumps are only looks.")]
            [Unit("m")][Min(0.05f)] public float knotRadius = 0.25f;
            [Tooltip("Its weight at base size. Grows with its volume (× size³).")]
            [Unit("kg")][Min(1f)] public float knotMass = 60f;
            [Tooltip("How much the knot's lumps squash and trail behind as it moves. 0 = firm, 1 = jelly.")]
            [Range(0f, 1f)] public float knotWobble = 0.5f;

            [Header("Tentacles")]
            [Tooltip("How many tentacles it has at base size. Bigger ones grow more (up to 16), smaller ones fewer.")]
            [Range(3, 16)] public int tentacleCount = 10;
            [Tooltip("Average tentacle length at base size. This is its reach.")]
            [Unit("m")][Min(0.5f)] public float tentacleLength = 2.8f;
            [Tooltip("How different its tentacles are in length: each is up to this share longer or shorter than average.")]
            [Range(0f, 0.6f)] public float tentacleLengthVariation = 0.35f;
            [Tooltip("How thick a tentacle is at its root, at base size.")]
            [Unit("m")][Min(0.01f)] public float tentacleThickness = 0.08f;
        }

        /// <summary>
        /// Biomass is the one currency (claude/claimant-behavior.md). Every machine works the body out from it, so only
        /// biomass is synced. Size = cube root of (biomass ÷ Biomass At Base Size): twice the biomass is 26% bigger.
        /// </summary>
        [Serializable]
        public sealed class Growth
        {
            [Header("Biomass")]
            [Tooltip("Biomass a new one has, unless whoever spawns it says otherwise (the console: spawn claimant x y z biomass).")]
            [Min(1f)] public float startingBiomass = 20f;
            [Tooltip("The biomass at which it's exactly the size in Body (size 1).")]
            [Min(1f)] public float biomassAtBaseSize = 20f;
            [Tooltip("It never gets bigger than this. About 107 keeps it no bigger than the truck.")]
            [Min(1f)] public float maxBiomass = 207f;
            [Tooltip("It never gets smaller than this, however much it loses.")]
            [Min(0.5f)] public float minBiomass = 3f;

            [Header("What biomass buys")]
            [Tooltip("Fewest tentacles it has, however small it is.")]
            [Range(3, 16)] public int minTentacles = 4;
            [Tooltip("Its health: this × its biomass. 50 × 20 = 1000.")]
            [Min(0.1f)] public float healthPerBiomass = 50f;
            [Tooltip("How much faster bigger ones run: top speed × (1 − this + this × size). 0 = size doesn't matter.")]
            [Range(0f, 1f)] public float speedBonusFromSize = 0.5f;

            [Header("Losing and regrowing tentacles")]
            [Tooltip("Biomass a cut-off tentacle takes with it, as a multiple of one tentacle's share (biomass ÷ tentacles). " +
                     "Shot up, it gets smaller and hungrier. 0 = cutting costs nothing.")]
            [Range(0f, 2f)] public float biomassLostPerSeveredTentacle = 1f;
            [Tooltip("How long a tentacle takes to grow back, or out as it gets bigger. It grows one at a time.")]
            [Unit("s")][Min(0.1f)] public float tentacleRegrowTime = 3f;

            /// <summary>How big it is next to its Body size.</summary>
            public float Scale(float biomass) => Mathf.Pow(Mathf.Max(biomass, 0.01f) / biomassAtBaseSize, 1f / 3f);

            /// <summary>How many tentacles this much biomass grows: Body's count at size 1, along 2 + (count − 2) × size.</summary>
            public int Tentacles(float biomass, int countAtBaseSize) =>
                Mathf.Clamp(Mathf.RoundToInt(2f + (countAtBaseSize - 2) * Scale(biomass)), minTentacles, ClaimantJobs.Most);
        }

        [Serializable]
        public sealed class Movement
        {
            [Header("Speed")]
            [Tooltip("What counts as ground under it (standing, and where dead tentacles lie). Leave vehicles out.")]
            public LayerMask groundLayers = 1;

            [Tooltip("Top speed when it isn't hungry. Its tentacles won't reel it in faster than this.")]
            [Unit("m/s")][Min(1f)] public float calmTopSpeed = 24f;

            [Tooltip("Top speed when it's starving.")]
            [Unit("m/s")][Min(1f)] public float desperateTopSpeed = 34f;

            [Tooltip("How much slower it is when it's nearly dead. 0.7 = 70% slower. Lost tentacles and lost health count equally.")]
            [Range(0f, 1f)] public float woundedSlowdown = 0.7f;

            [Header("Ropes (each holding tentacle is a rope that only pulls)")]
            [Tooltip("How hard one tentacle can pull, as a multiple of the claimant's own weight.")]
            [Min(0f)] public float pullPerTentacle = 2.4f;
            [Tooltip("The most all its tentacles together can pull, as a multiple of its weight. Stops many holds adding up " +
                     "to a slingshot. Below ~1.5 hard braking shakes it off the truck.")]
            [Min(0.5f)] public float maxTotalPull = 2.5f;

            [Tooltip("How fast a tentacle reels it in toward its hold, on top of keeping up with how fast it's already going.")]
            [Unit("m/s")][Min(0f)] public float reelInSpeed = 8f;

            [Tooltip("How far a rope stretches before it pulls as hard as it can. Higher = soft, gooey lurching; " +
                     "lower = stiff ropes that snap it about.")]
            [Unit("m")][Range(0.05f, 1f)] public float ropeStretch = 0.35f;

            [Tooltip("How much ropes resist bouncing. 1 = no bounce; below 1 they twang; above 1 they feel like syrup.")]
            [Range(0.2f, 2f)] public float ropeBounceDamping = 1f;

            // With Swing Braking at 2, stopping from 24 m/s puts the zone about 18 m out. If it now creeps in too early and looks timid, raise Swing Braking (the zone shrinks as braking gets stronger) or drop ArrivingMargin to about 1.2.
            // With Swing Braking at 0, byBraking is infinite, so it would ease off everywhere.That was already a broken setting, but now you'd see it as a claimant that barely moves.
            [Tooltip("How quickly its holds brake motion it doesn't want: swinging, overshooting, coming in too fast. " +
                     "Never slows it heading for its goal. 0 = swings like a pendulum; 2 = a wobble or two; 6 = stops dead.")]
            [Unit("1/s")][Range(0f, 10f)] public float swingBraking = 2f;
         
            [Tooltip("When it's stuck, how much its ropes pump to swing it free.")]
            [Range(0f, 0.4f)] public float stuckSwingPump = 0.15f;

            [Header("Reaching for holds")]
            [Tooltip("How fast a tentacle strikes at a new hold, on top of how fast it's moving.")]
            [Unit("m/s")][Min(0.5f)] public float tentacleStrikeSpeed = 14f;

            [Tooltip("Tentacles reaching for new holds at once while it has a steady hold. (In a panic, all of them.)")]
            [Range(1, 8)] public int tentaclesReachingAtOnce = 3;
        }

        [Serializable]
        public sealed class Clinging
        {
            [Tooltip("What one tentacle can comfortably hold against (m/s² of swerving and braking). " +
                     "Higher = it needs fewer on the truck and is harder to shake off.")]
            [FormerlySerializedAs("holdStrengthPerHand")][Unit("m/s²")][Min(0.1f)] public float holdStrengthPerTentacle = 2f;
            [Tooltip("Extra tentacles it keeps holding on when it isn't hungry. Hungry, it spares fewer.")]
            [FormerlySerializedAs("spareHands")][Range(0, 5)] public int spareTentacles = 2;
            [Tooltip("After being thrown off it keeps one more tentacle on per fall, up to this many, however hungry it is.")]
            [FormerlySerializedAs("maxExtraHandsFromFalls")][Range(0, 3)] public int maxExtraTentaclesFromFalls = 2;
            [Tooltip("How quickly it forgets a rough ride. Lower = it keeps clinging with more tentacles for longer after a swerve.")]
            [Unit("m/s²/s")][Min(0f)] public float swerveForgetRate = 6f;
            [Tooltip("Pushed this hard (m/s) within about half a second, every hold is torn off. Higher = harder to blow off. " +
                     "Blasts always tear it off.")]
            [Unit("m/s")][Min(0.1f)] public float shakeOffSpeed = 6f;
            [Tooltip("The heaviest one a Longinus spear drags off, through its body. Heavier ones are only held to what's right behind " +
                     "them. A normal one is 60 kg, twice as wide is 480.")]
            [Unit("kg")][Min(1f)] public float heaviestCarried = 150f;
            [Tooltip("How long a normal-sized one has to strain as hard as it can to tear off a tentacle that's nailed down. Bigger " +
                     "ones take less. Higher = a better leash.")]
            [Unit("s")][Min(0.1f)] public float nailedTearTime = 5f;
        }

        [Serializable]
        public sealed class Eating
        {
            [Header("Choosing food")]
            [Tooltip("How much distance puts it off: food this far away scores half as much as food right here.")]
            [Unit("m")][Min(1f)] public float foodDistanceFalloff = 25f;
            [Tooltip("How much better other food has to look before it switches. 1.3 = 30% better.")]
            [Range(1f, 3f)] public float foodSwitchMargin = 1.3f;

            [Header("Danger: armed, standing people near food")]
            [Tooltip("People with a gun in hand within this distance of food make it dangerous.")]
            [Unit("m")][Min(0f)] public float dangerRadius = 15f;
            [Tooltip("Danger from each armed person, at base size. Bigger ones fear them less (÷ size^1.5).")]
            [Min(0f)] public float dangerPerArmedPerson = 0.8f;

            [Header("Grabbing and dragging")]
            [Tooltip("How far from food it stops to grab it, as a share of its average tentacle length. " +
                     "Higher = it grabs from further and drags it in longer.")]
            [Range(0.2f, 1f)] public float grabFoodAtReach = 0.65f;
            [Tooltip("Tentacles it puts on food at once. The rest keep it moving and braced.")]
            [Range(1, 6)] public int tentaclesOnFood = 3;
            [Tooltip("The most its tentacles pull food with, in total. The claimant feels it back, so heavy food anchors it. " +
                     "A 70 kg body comes in at about this ÷ 70 m/s².")]
            [Unit("N")][Min(10f)] public float foodDragForce = 900f;

            [Header("Absorbing")]
            [Tooltip("Food this close to its knot gets absorbed (at base size; bigger ones reach further).")]
            [Unit("m")][Min(0.1f)] public float absorbReach = 0.9f;
            [Tooltip("Biomass it absorbs per second at base size. Bigger ones absorb faster (× size²).")]
            [Unit("biomass/s")][Min(0.1f)] public float absorbRate = 3f;
            [Tooltip("Biomass that takes its hunger all the way from 1 (starving) to 0 (full).")]
            [Min(1f)] public float biomassForFullMeal = 30f;
            [Tooltip("How fast it can move while absorbing, next to its usual speed.")]
            [Range(0.05f, 1f)] public float speedWhileAbsorbing = 0.3f;
        }

        [Serializable]
        public sealed class Mood
        {
            [Tooltip("How often it reconsiders what it wants. Slower = easier to surprise.")]
            [Unit("s")][Min(0.05f)] public float thinkInterval = 0.3f;

            [Header("Personality (each one rolls its own, between min and max)")]
            [Tooltip("How well it judges danger. Dumb ones (0) badly underrate armed people; smart ones (1) see them for what they are.")]
            [Range(0f, 1f)] public float minIntelligence = 0.2f;
            [Range(0f, 1f)] public float maxIntelligence = 0.6f;
            [Tooltip("How much smarter it gets as it grows: + this × (size − 1).")]
            [Min(0f)] public float intelligenceFromSize = 0.3f;
            [Tooltip("How willing it is to take on food that fights back, and to fight rather than flee. 0 = timid, 1 = reckless.")]
            [Range(0f, 1f)] public float minAggression = 0.3f;
            [Range(0f, 1f)] public float maxAggression = 0.8f;

            [Header("Hunger (0 full .. 1 starving)")]
            [Tooltip("How fast hunger grows. Twice this while the truck is getting away.")]
            [Min(0f)] public float hungerGrowthPerSecond = 0.02f;
            [Tooltip("How much hungrier it gets each time it's thrown off or gives up on someone.")]
            [Min(0f)] public float hungerPerFailure = 0.25f;

            [Header("Fear (0 calm .. 1 terrified)")]
            [Tooltip("How much losing health frightens it. 4 = losing a quarter of its health at once terrifies it.")]
            [Min(0f)] public float fearFromDamage = 4f;
            [Tooltip("How fast being on fire frightens it, a second. 1.5 = terrified in under a second.")]
            [Min(0f)] public float fearFromFire = 1.5f;
            [Tooltip("Fear from being run through or nailed down by a spear, on top of the damage. Higher = it tries to get away instead of fighting on.")]
            [Min(0f)] public float fearFromSpear = 0.3f;
            [Tooltip("How long a full fright takes to wear off.")]
            [Unit("s")][Min(0.1f)] public float fearFadeTime = 7f;
            [Tooltip("How much hunger a full fright takes away.")]
            [Range(0f, 1f)] public float hungerLostToFear = 0.5f;

            [Header("Fleeing: when fear > Flee At + aggression × hunger × Nerve")]
            [Tooltip("Fear at which a timid, full one flees.")]
            [Range(0f, 1f)] public float fleeAt = 0.25f;
            [Tooltip("How much aggression and hunger keep it fighting through fear.")]
            [Min(0f)] public float nerve = 1.2f;
            [Tooltip("Extra fear it stands while it's absorbing food: it doesn't want to leave a meal.")]
            [Range(0f, 1f)] public float nerveWhileEating = 0.2f;
            [Tooltip("How far it runs, out from the truck's edge, when terrified.")]
            [Unit("m")][Min(1f)] public float fleeDistance = 25f;
        }

        [Serializable]
        public sealed class Grudges
        {
            [Header("What starts one")]
            [Tooltip("Damage from one person that makes it go after them.")]
            [Min(1f)] public float damageToProvoke = 150f;
            [Tooltip("Standing closer than this to it while it's on the truck annoys it.")]
            [Unit("m")][Min(0f)] public float personalSpace = 2.5f;
            [Tooltip("How long someone can stand that close before it goes after them.")]
            [Unit("s")][Min(0.1f)] public float personalSpaceTime = 8f;
            [Tooltip("How much it blames the driver each time the truck throws it off. Over 1 = once is enough to come for them.")]
            [Range(0f, 2f)] public float driverBlamePerThrowOff = 1.25f;

            [Header("How long one lasts")]
            [Tooltip("How long it takes to get over being completely annoyed.")]
            [Unit("s")][Min(0.1f)] public float grudgeFadeTime = 40f;
            [Tooltip("How long it remembers who to blame.")]
            [Unit("s")][Min(1f)] public float blameMemoryTime = 180f;
            [Tooltip("How long it chases someone before it cuts its losses.")]
            [Unit("s")][Min(1f)] public float giveUpChasingAfter = 12f;

            [Header("Throwing them")]
            [Tooltip("How long one tentacle has to hold someone before it throws them. Two take half as long.")]
            [Unit("s")][Min(0f)] public float grabTimeToThrow = 0.8f;
            [Tooltip("How hard it throws them upward.")]
            [Unit("m/s")][Min(0f)] public float throwUpSpeed = 7f;
            [Tooltip("How hard it throws them away from the truck.")]
            [Unit("m/s")][Min(0f)] public float throwOutSpeed = 6f;
        }

        [Serializable]
        public sealed class Wounds
        {
            [Tooltip("Damage one tentacle takes before it's cut off.")]
            [Min(1f)] public float tentacleHealth = 20f;
            [Tooltip("Extra damage to its total health when a tentacle is cut off.")]
            [Min(0f)] public float severDamageToBody = 60f;
            [Tooltip("Damage to one tentacle that makes it lose its grip.")]
            [Min(1f)] public float damageToLoseGrip = 60f;

            [Header("Being hit (looks only, every machine)")]
            [Tooltip("What a hit on it looks and sounds like (its goo) instead of the weapon's world impact.")]
            public Hotshot.Combat.SurfaceFx hitFx;
            [Tooltip("How hard a hit shoves the knot's lumps (m/s per unit of strength; a 30-damage hit is 1).")]
            [Min(0f)] public float knotFlinch = 2.5f;
            [Tooltip("How far a hit whips the tentacle points near it (m per unit of strength), so they snap back.")]
            [Min(0f)] public float tentacleFlinch = 0.12f;
            [Tooltip("How far from the hit (m, at base size) the tentacles feel it.")]
            [Min(0f)] public float flinchReach = 0.8f;
        }
    }
}
