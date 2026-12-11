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
        [Tooltip("How it's made. Read when it spawns.")]
        public Build build = new();
        [Tooltip("Getting around on the ground.")]
        public Running running = new();
        [Tooltip("Its physics body, and the hands that hold it on. Read when it spawns (mass, size) or as it goes (the rest).")]
        public Physical physical = new();
        [Tooltip("Holding on to the truck, and working there.")]
        public Grip grip = new();
        [Tooltip("How it feels about things, and how quickly that changes.")]
        public Temperament temperament = new();
        [Tooltip("Who it goes after, and what it does to them.")]
        public People people = new();
        [Tooltip("What it takes to hurt it. Its total health is on the Health component.")]
        public Toughness toughness = new();

        [Serializable]
        public sealed class Build
        {
            public Material material;
            [Range(4, 7)] public int arms = 5;
            [Unit("m")][Min(1f)] public float armLength = 2.6f;
            [Tooltip("How different the arms are in length. 0 looks like a spider.")]
            [Range(0f, 0.5f)] public float uneven = 0.36f;
            [Tooltip("Bounds per second at full speed.")]
            [Range(1f, 5f)] public float cadence = 2.5f;
            [Tooltip("How much the lumps of the body trail behind its movement.")]
            [Range(0f, 1f)] public float looseness = 0.5f;
        }

        [Serializable]
        public sealed class Running
        {
            [Tooltip("What it runs on. Leave vehicles out.")]
            public LayerMask ground = 1;
            [Tooltip("How fast it runs when it isn't in a hurry.")]
            [Unit("m/s")][Min(1f)] public float calmSpeed = 24f;
            [Tooltip("How fast it runs when it's desperate.")]
            [Unit("m/s")][Min(1f)] public float desperateSpeed = 34f;
            [Tooltip("How quickly it can speed up, slow down and turn. Lower = overshoots more when the vehicle brakes or swerves.")]
            [Unit("m/s²")][Min(1f)] public float acceleration = 12f;
            [Tooltip("How much slower it is when it's nearly dead. 0.4 = 40% slower. Lost arms and lost health count equally.")]
            [Range(0f, 1f)] public float slowedByWounds = 0.4f;
            [Tooltip("How fast it runs with the cargo, next to without it.")]
            [Range(0.1f, 1f)] public float speedWithCargo = 0.75f;
        }

        [Serializable]
        public sealed class Physical
        {
            [Unit("kg")][Min(1f)] public float mass = 60f;
            [Tooltip("The physics sphere it collides with (the lumps are only looks). Read when it spawns.")]
            [Unit("m")][Min(0.05f)] public float radius = 0.45f;
            [Tooltip("A vehicle hitting it this hard on the ground or in the air sends it tumbling.")]
            [Unit("m/s")][Min(0f)] public float knockSpeed = 7f;
            [Tooltip("Most force one hand can take before it's torn off its hold.")]
            [Unit("N")][Min(0f)] public float armStrength = 1200f;
            [Tooltip("How stiffly its hands hold it, together, as a frequency. Higher = swings less.")]
            [Unit("Hz")][Min(0.1f)] public float frequency = 4f;
            [Tooltip("1 = no bounce, lower = springier.")]
            [Range(0f, 2f)] public float dampingRatio = 0.9f;
            [Tooltip("How close its hands reel its body in to what they hold (from the middle of its body).")]
            [Unit("m")][Min(0f)] public float restLength = 0.9f;
            [Tooltip("How fast its hands reel it in. Only as hard as the other hands allow.")]
            [Unit("m/s")][Min(0f)] public float reelSpeed = 1.5f;
            [Tooltip("Hand speed reaching for a new hold, calmly.")]
            [Unit("m/s")][Min(0.5f)] public float handSpeed = 6f;
            [Tooltip("Hand speed with fewer than two hands holding.")]
            [Unit("m/s")][Min(0.5f)] public float panicHandSpeed = 16f;
            [Tooltip("How high a hand arcs off the surface on its way to a new hold.")]
            [Unit("m")][Min(0f)] public float lift = 0.35f;
            [Tooltip("Favourite hold distance from the shoulder, as a share of the arm's length.")]
            [Range(0.2f, 1f)] public float idealReach = 0.6f;
            [Tooltip("Hands moving to new holds at once while it has a steady hold.")]
            [Range(1, 6)] public int maxMoving = 2;
            [Tooltip("Climbing: how often the hand furthest behind lets go to reach again nearer.")]
            [Unit("s")][Min(0.05f)] public float regripInterval = 0.35f;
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
            [Tooltip("How long one hand takes to pull one strap off.")]
            [Unit("s")][Min(0.1f)] public float pullTime = 7f;
        }

        [Serializable]
        public sealed class Temperament
        {
            [Tooltip("How often it reconsiders. Slower = easier to surprise.")]
            [Unit("s")][Min(0.05f)] public float reactionTime = 0.3f;
            [Tooltip("How fast its hunger for the cargo grows. Twice this while the truck is getting away.")]
            [Min(0f)][FormerlySerializedAs("urgencyPerSecond")] public float hungerPerSecond = 0.02f;
            [Tooltip("How much hungrier it gets each time it's thrown off, or gives up on someone.")]
            [Min(0f)][FormerlySerializedAs("urgencyPerFailure")] public float hungerPerFailure = 0.25f;
            [Tooltip("How much losing health frightens it. 4 = losing a quarter of its health at once is enough to terrify it.")]
            [Min(0f)] public float fearfulness = 4f;
            [Tooltip("How long a full fright takes to wear off.")]
            [Unit("s")][Min(0.1f)] public float calmDownTime = 7f;
            [Tooltip("How much hunger a full fright takes away.")]
            [Range(0f, 1f)] public float calmedByFright = 0.5f;
            [Tooltip("At its opening, it waits for the truck to be steady for this long before it leaps. Hunger cuts this short, down to nothing.")]
            [Unit("s")][Min(0f)] public float steadyTime = 2f;
            [Tooltip("The ride is steady while the truck is speeding up, braking and turning less hard than this. Hunger raises it.")]
            [Unit("m/s²")][Min(0f)] public float steadyLoad = 4f;
            [Tooltip("How much longer it waits near where it was last thrown off. 2 = three times as long.")]
            [Min(0f)] public float wariness = 2f;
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
