using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Who it is: rolled once when it spawns (between the profile's Mood > Personality mins and maxes), never changed.
    /// Intelligence also grows with its size. Server only, like the mind.
    ///
    ///   Intelligence: how well it judges danger (and, with groups, how well it works with others).
    ///   Aggression:   how willing it is to take food that fights back, and to fight rather than flee.
    /// </summary>
    public sealed class ClaimantTraits
    {
        private readonly ClaimantMind _me;
        private readonly float _bornIntelligence;

        public ClaimantTraits(ClaimantMind me)
        {
            _me = me;
            ClaimantProfile.Mood mood = me.Profile.mood;
            _bornIntelligence = Random.Range(mood.minIntelligence, mood.maxIntelligence);
            Aggression = Random.Range(mood.minAggression, mood.maxAggression);
        }

        public float Aggression { get; }

        /// <summary>Its own intelligence, plus what its size has added (bigger is smarter).</summary>
        public float Intelligence =>
            Mathf.Clamp01(_bornIntelligence + _me.Profile.mood.intelligenceFromSize * (_me.Body.Scale - 1f));

        /// <summary>
        /// How dangerous something really dangerous looks to it: a dumb one underrates it (× 0.35 at intelligence 0),
        /// and an aggressive one shrugs it off (× 0.4 at aggression 1, × 1.4 at 0).
        /// </summary>
        public float Judge(float danger) => danger * (0.35f + 0.65f * Intelligence) * (1.4f - Aggression);

        /// <summary>The fear it can stand before it runs: more when it's aggressive and hungry, and while eating.</summary>
        public float FleeAt(bool eating)
        {
            ClaimantProfile.Mood mood = _me.Profile.mood;
            return mood.fleeAt + Aggression * _me.Feelings.Hunger * mood.nerve + (eating ? mood.nerveWhileEating : 0f);
        }
    }
}
