using System.Collections.Generic;
using UnityEngine;
using Hotshot.Actors;
using Hotshot.Characters;
using Hotshot.World;

namespace Hotshot.Claimants
{
    /// <summary>
    /// What it can tell about the food around it. The urges only ever ask two things: can I sense this, and how
    /// dangerous is it to go for? Better perception goes in here and nothing else has to change. Server only, like the mind.
    ///
    /// Who's around comes from ActorRegistry. People: every spawned character (Tick), for grudges (ClaimantTemper), which
    /// need what only a character has (their seat). Food: within the food's Sense Range, through walls. Danger: every
    /// armed actor on its feet within Danger Radius of the food, the food too if it's one of them. This is the real danger: how it looks to this
    /// claimant is ClaimantTraits.Judge. Next (groups): other claimants.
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
        private readonly List<CharacterRoot> _people = new();

        public ClaimantSenses(ClaimantMind me) => _me = me;

        /// <summary>Every character it knows is around: players and NPCs, spawned.</summary>
        public IReadOnlyList<CharacterRoot> People => _people;

        /// <summary>Every frame: who's around.</summary>
        public void Tick()
        {
            _people.Clear();
            foreach (IActor actor in ActorRegistry.All)
                if (actor is CharacterRoot who) _people.Add(who);
        }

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
            foreach (IActor who in ActorRegistry.All)
                if (who.IsArmed && !who.IsDown && (who.Position - at).sqrMagnitude <= radius * radius) armed++;
            float scale = _me.Body.Scale;
            return armed * eating.dangerPerArmedPerson / (scale * Mathf.Sqrt(scale));
        }
    }
}
