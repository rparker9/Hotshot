using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>What it's after right now. ClaimantMind decides it; the motor and body act on it.</summary>
    public enum ClaimantMood
    {
        Drawn,       // working at the cargo, carefully
        Desperate,   // all in on the cargo, barely holding on
        Carrying,    // has it
    }

    /// <summary>Rules about moods that more than one part needs, so they're written once.</summary>
    public static class ClaimantMoodRules
    {
        /// <summary>
        /// How many arms are busy with the cargo (the first ones). The rest hold on: every hand doing something
        /// is a hand not holding the truck.
        /// </summary>
        public static int BusyArms(this ClaimantMood mood, int arms) => mood switch
        {
            ClaimantMood.Desperate => arms > 5 ? arms - 2 : arms - 1,
            _ => 2,
        };

        /// <summary>How much harder each holding arm works than if they all held on. 1 = all of them do.</summary>
        public static float Burden(this ClaimantMood mood, int arms) =>
            (float)arms / Mathf.Max(1, arms - mood.BusyArms(arms));
    }
}