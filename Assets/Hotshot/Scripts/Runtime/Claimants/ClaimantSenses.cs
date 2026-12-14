using UnityEngine;
using Hotshot.Characters;
using Hotshot.World;

namespace Hotshot.Claimants
{
    /// <summary>
    /// What it can tell about the food around it. The urges only ever ask two things: can I sense this, and how
    /// dangerous is it to go for? Better perception goes in here and nothing else has to change. Server only, like the mind.
    ///
    /// Now: range only. Anything within the food's Sense Range is sensed, through walls. Danger is every armed,
    /// standing person (anyone it knows of: ClaimantTemper's people) within Danger Radius of the food, the food too if
    /// it's one of them. This is the real danger: how it looks to this claimant is ClaimantTraits.Judge.
    ///
    /// Later, each a method here feeding Sense (how strongly) or Danger:
    ///   - Sight: a line of sight from the knot to the food (Physics.Linecast against the ground layers). Seen food is
    ///     certain; food it can't see it only knows about through the other senses.
    ///   - Smell: strong food (the cargo) carries further downwind; a bleeding person smells stronger. Smell gives a
    ///     direction, not a point, so it searches the last bit.
    ///   - Hearing: gunfire and engines draw attention, but aren't food.
    ///   - Memory: where it last sensed something, fading, so food that goes out of range isn't forgotten at once.
    ///   - Intelligence (claude/claimant-behavior.md): a dumb one judges distance and danger badly.
    /// </summary>
    public sealed class ClaimantSenses
    {
        private readonly ClaimantMind _me;

        public ClaimantSenses(ClaimantMind me) => _me = me;

        /// <summary>It can sense this food, and how far off it is (m).</summary>
        public bool Sense(Organic food, out float distance)
        {
            distance = Vector3.Distance(_me.Body.transform.position, food.Center);
            return distance <= food.SenseRange;
        }

        /// <summary>
        /// How dangerous this food really is to go for: 0 = safe. Each armed, standing person near it adds Danger Per
        /// Armed Person, less for a bigger claimant (÷ size^1.5). Not yet shared among claimants going for it (groups).
        /// </summary>
        public float Danger(Organic food) => DangerAt(food.Center);

        /// <summary>The same, for any point (world).</summary>
        public float DangerAt(Vector3 at)
        {
            ClaimantProfile.Eating eating = _me.Profile.eating;
            float radius = eating.dangerRadius, armed = 0f;
            foreach (ClaimantTemper.Person person in _me.Temper.People)
            {
                CharacterRoot who = person.Who;
                if (who == null || !who.IsSpawned || (who.Ragdoll != null && who.Ragdoll.IsDown)) continue;
                if (who.Loadout == null || who.Loadout.InHandWeapon == null) continue;
                if ((who.transform.position - at).sqrMagnitude <= radius * radius) armed++;
            }
            float scale = _me.Body.Scale;
            return armed * eating.dangerPerArmedPerson / (scale * Mathf.Sqrt(scale));
        }
    }
}
