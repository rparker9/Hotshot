using System;
using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// What it feels, each from 0 to 1. Things that happen push these, and time fades them. They never decide
    /// anything: the urges read them. (How it feels about each person is ClaimantTemper, and pain is ClaimantWounds.)
    /// </summary>
    [Serializable]
    public sealed class ClaimantFeelings
    {
        [Tooltip("0 = patient and careful, 1 = reckless. Drag it while playing to see what it does.")]
        [SerializeField, Range(0f, 1f)] private float hunger;
        [Tooltip("0 = calm, 1 = terrified. Drag it while playing to see what it does.")]
        [SerializeField, Range(0f, 1f)] private float fear;

        private ClaimantProfile.Mood _mood;

        public float Hunger => hunger;
        public float Fear => fear;

        public void Begin(ClaimantProfile profile) => _mood = profile.mood;

        /// <summary>It gets hungrier the longer this takes, unless it's too scared to think about it.</summary>
        public void Tick(bool gettingAway, float dt)
        {
            float rate = _mood.hungerGrowthPerSecond * (gettingAway ? 2f : 1f) * (1f - fear);
            hunger = Mathf.Clamp01(hunger + rate * dt);
            fear = Mathf.MoveTowards(fear, 0f, dt / _mood.fearFadeTime);
        }

        /// <summary>Lost this share of its health. Fright takes the edge off its hunger.</summary>
        public void Hurt(float share)
        {
            Frightened(_mood.fearFromDamage * share);
        }

        /// <summary>Something frightened it this much, without hurting it as such (being on fire).</summary>
        public void Frightened(float amount)
        {
            float fright = Mathf.Min(1f - fear, amount);
            fear += fright;
            hunger = Mathf.Clamp01(hunger - _mood.hungerLostToFear * fright);
        }

        /// <summary>Thrown off, or gave up on something. It wants it all the more.</summary>
        public void Failed() => hunger = Mathf.Clamp01(hunger + _mood.hungerPerFailure);

        /// <summary>Ate this share of a full meal (negative: lost that much, and it's hungrier for it).</summary>
        public void Fed(float share) => hunger = Mathf.Clamp01(hunger - share);
    }
}
