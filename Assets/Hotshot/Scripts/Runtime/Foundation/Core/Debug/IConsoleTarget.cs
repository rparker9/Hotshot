using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Core
{
    /// <summary>
    /// A debug subject the console can act on (remove, kill, tp...): a claimant, a character, a vehicle. Targets are
    /// the same things the debug overlay shows, so a system's subject implements this too and registers once
    /// (DebugSubjects.Add). Selectors (@s @p @l @e) pick from DebugSubjects.Live.
    ///
    /// The actions run on the HOST only, and never throw for a target they don't apply to: they say why it was skipped
    /// (TargetResult.Skip("can't die yet")), and the console sums that up for the player.
    /// </summary>
    public interface IConsoleTarget : IDebugSubject
    {
        /// <summary>Its type for @e[type=…]: one of ConsoleTypes.All (claimant, npc, player, vehicle).</summary>
        string TargetType { get; }
        /// <summary>Its NetworkObject: its id (the same on every machine) and its owner.</summary>
        NetworkObject TargetObject { get; }
        /// <summary>Where it is: a character's feet, a claimant's body, a vehicle's root.</summary>
        Vector3 TargetPosition { get; }
        /// <summary>Where something sent to it (tp … &lt;target&gt;) arrives: beside it or on top, not inside it.</summary>
        Vector3 TargetArrival { get; }

        TargetResult Remove();
        TargetResult Kill();
        TargetResult KnockDown();
        /// <summary>No control of itself for this long (s).</summary>
        TargetResult Stun(float seconds);
        /// <summary>To this spot (its feet or body there), upright, stopped.</summary>
        TargetResult Teleport(Vector3 to);
        TargetResult Flip();
        /// <summary>A downed character gets up; a dead player comes back. Nothing else can.</summary>
        TargetResult Revive() => TargetResult.Skip("can't be revived");
        /// <summary>"ammo" or "forms".</summary>
        TargetResult Give(string what);
    }

    /// <summary>What a target did with an action: did it (in the past tense: "killed"), or skipped it and why.</summary>
    public readonly struct TargetResult
    {
        public readonly bool Done;
        /// <summary>Done: what was done ("killed", "wrecked"). Skipped: why ("can't die yet").</summary>
        public readonly string Text;

        private TargetResult(bool done, string text)
        {
            Done = done;
            Text = text;
        }

        public static TargetResult Did(string what) => new(true, what);
        public static TargetResult Skip(string why) => new(false, why);
    }

    /// <summary>The target types, and how they read in a sentence.</summary>
    public static class ConsoleTypes
    {
        public const string Claimant = "claimant", Npc = "npc", Player = "player", Vehicle = "vehicle";
        public static readonly string[] All = { Claimant, Npc, Player, Vehicle };

        /// <summary>"4 claimants", "1 NPC".</summary>
        public static string Count(string type, int n)
        {
            string noun = type == Npc ? "NPC" : type;
            return n == 1 ? $"1 {noun}" : $"{n} {noun}s";
        }
    }
}
