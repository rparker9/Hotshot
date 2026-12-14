using UnityEngine;
using Hotshot.World;

namespace Hotshot.Claimants
{
    /// <summary>
    /// What it can tell about the food around it. The urges only ever ask two things: can I sense this, and how
    /// dangerous is it to go for? Better perception goes in here and nothing else has to change. Server only, like the mind.
    ///
    /// Now: range only. Anything within the food's Sense Range is sensed, through walls, and nothing is dangerous.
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
        /// How dangerous going for this food looks: 0 = safe. STUB, always 0 for now. Planned: armed people near it,
        /// shared among the claimants going for it (see claude/claimant-behavior.md, "Choosing food" and "Groups").
        /// </summary>
        public float Danger(Organic food) => 0f;
    }
}
