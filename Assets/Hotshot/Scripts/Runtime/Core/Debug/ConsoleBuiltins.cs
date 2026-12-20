using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Hotshot.Core
{
    /// <summary>
    /// The console's own commands: spawn (the kinds come from their systems), the actions on targets (remove, kill,
    /// knockdown, stun, tp, flip, give: each target does its part, IConsoleTarget), timescale, binds, help and clear.
    /// Documented for players in the "Hotshot console commands" doc; keep the two in step.
    /// </summary>
    public static class ConsoleBuiltins
    {
        private static readonly string[] TargetChoices =
        {
            "@s", "@p", "@l", "@e", "@e[type=claimant]", "@e[type=npc]", "@e[type=player]", "@e[type=vehicle]",
        };

        /// <summary>What Targets and TargetOrPosition suggest.</summary>
        public static IEnumerable<string> Selectors => TargetChoices;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            ConsoleCommands.Add(new ConsoleCommand
            {
                Name = "spawn", OnHost = true, Summary = "Spawns something",
                Args = new[]
                {
                    ConsoleArg.Choice("claimant | npc | food | zerog", () => ConsoleCommands.SpawnNames),
                    ConsoleArg.Position(optional: true), ConsoleArg.Number("biomass", optional: true),
                },
                Details = "Left out, the position is the point under your crosshair. Biomass (claimants only) comes after " +
                          "the position, so setting it means writing one.",
                LiveDetails = ConsoleCommands.SpawnDetails,
                Examples = new[] { "spawn claimant", "spawn claimant ^ ^ ^15 120", "spawn npc ~ ~ ~4", "spawn food 12 0 -40" },
                Run = Spawn,
            });

            AddAction("remove", "Despawns them", "Players and vehicles can't be removed.",
                      new[] { "remove @l", "remove @e[type=claimant]", "remove @e[type=npc]" }, t => t.Remove());
            AddAction("kill", "Kills them", "Through their health, as if shot: a claimant dies and stays as a body, a " +
                      "vehicle is wrecked, a player goes down (kill again to finish them; alone, they die at once), an NPC dies (its body is cleared after a minute).",
                      new[] { "kill @l", "kill @e[type=claimant]", "kill @e[type=vehicle]" }, t => t.Kill());
            AddAction("revive", "Gets the downed up, brings dead players back", "Downed players get up where they lie " +
                      "with their revive health; dead players come back at the PlayerSpawn with full health. NPCs stay dead.",
                      new[] { "revive @s", "revive @e[type=player]" }, t => t.Revive());
            AddAction("knockdown", "Knocks them off their feet", "Characters ragdoll; claimants are thrown off what they " +
                      "hold. Seated characters and anything already down are skipped.",
                      new[] { "knockdown @s", "knockdown @l", "knockdown @e[type=npc]" }, t => t.KnockDown());
            ConsoleCommands.Add(new ConsoleCommand
            {
                Name = "stun", OnHost = true, Summary = "Takes away their control for a while",
                Args = new[] { ConsoleArg.Targets(), ConsoleArg.Number("seconds", optional: true) },
                Details = "0.1 to 60 seconds; 3 if left out. Characters go limp, claimants let go of everything, vehicles " +
                          "ignore the driver. A longer stun replaces a shorter one. Seated characters are skipped.",
                Examples = new[] { "stun @s", "stun @l 5", "stun @e[type=vehicle] 3", "stun @e 10" },
                Run = call =>
                {
                    List<IConsoleTarget> targets = call.Targets();
                    float seconds = call.OptionalNumber("seconds", 0.1f, 60f, 3f);
                    call.End();
                    Act(call, targets, t => t.Stun(seconds), $" for {ConsoleCall.Show(seconds)} s");
                },
            });
            AddAction("flip", "Rights vehicles", "Upright, lifted 1.5 m, facing the way they faced, stopped.",
                      new[] { "flip @l", "flip @e[type=vehicle]" }, t => t.Flip());

            ConsoleCommands.Add(new ConsoleCommand
            {
                Name = "tp", OnHost = true, Summary = "Moves them",
                Args = new[] { ConsoleArg.Targets(), ConsoleArg.TargetOrPosition() },
                Details = "To a position, or to another thing (which must pick exactly one). Players and NPCs are stood " +
                          "upright; a seated character gets out first.",
                Examples = new[] { "tp @s ~ ~30 ~", "tp @l ^ ^ ^5", "tp @p @s", "tp @e[type=vehicle] @s" },
                Run = Teleport,
            });

            ConsoleCommands.Add(new ConsoleCommand
            {
                Name = "give", OnHost = true, Summary = "Refills ammo, or unlocks every gun form",
                Args = new[] { ConsoleArg.Targets(), ConsoleArg.Choice("ammo | forms", () => new[] { "ammo", "forms" }) },
                Details = "ammo fills every gun family's pool; forms unlocks every form of every family. Characters only.",
                Examples = new[] { "give @s ammo", "give @s forms", "give @e[type=player] ammo" },
                Run = call =>
                {
                    List<IConsoleTarget> targets = call.Targets();
                    string what = call.Choice("ammo or forms", new[] { "ammo", "forms" });
                    call.End();
                    Act(call, targets, t => t.Give(what));
                },
            });

            ConsoleCommands.Add(new ConsoleCommand
            {
                Name = "timescale", OnHost = true, Summary = "Shows or sets game speed",
                Args = new[] { ConsoleArg.Number("speed", optional: true) },
                Details = "0 to 4; 1 is normal, 0.25 quarter speed, 0 stops time. Applies to every machine; back to 1 " +
                          "when the game ends.",
                Examples = new[] { "timescale", "timescale 0.25", "timescale 1" },
                Run = call =>
                {
                    if (!call.More)
                    {
                        call.Say($"timescale is {ConsoleCall.Show(GamePause.Speed)}");
                        return;
                    }
                    float speed = call.Number("speed", 0f, 4f);
                    call.End();
                    ConsoleNet.ServerSetSpeed(speed);
                    call.Say($"timescale is now {ConsoleCall.Show(speed)}");
                },
            });

            ConsoleCommands.Add(new ConsoleCommand
            {
                Name = "bind", Summary = "Runs a command on a key",
                Args = new[] { ConsoleArg.Key("key", () => ConsoleBinds.KeyNames), ConsoleArg.Text("\"command\"") },
                Details = "The key runs the command while the console is closed, as if typed then (so ^ and the " +
                          "crosshair mean where you look when you press it). F1 to F12 (not F3) and the number pad. " +
                          "Kept on this machine between sessions.",
                Examples = new[] { "bind f5 \"spawn claimant ^ ^ ^15 60\"", "bind f6 \"remove @e[type=claimant]\"", "bind f7 \"knockdown @l\"" },
                Run = Bind,
            });

            ConsoleCommands.Add(new ConsoleCommand
            {
                Name = "unbind", Summary = "Removes binds",
                Args = new[] { ConsoleArg.Key("key | all", () => ConsoleBinds.KeyNames.Prepend("all")) },
                Examples = new[] { "unbind f7", "unbind all" },
                Run = call =>
                {
                    string word = call.Next("a key or all");
                    call.End();
                    if (word.ToLowerInvariant() == "all")
                    {
                        call.Say($"removed {ConsoleBinds.RemoveAll()} bind(s)");
                        return;
                    }
                    Key key = ConsoleBinds.Parse(word);
                    if (!ConsoleBinds.Remove(key)) throw new ConsoleError($"{ConsoleBinds.Name(key)} isn't bound");
                    call.Say($"{ConsoleBinds.Name(key)} unbound");
                },
            });

            ConsoleCommands.Add(new ConsoleCommand
            {
                Name = "binds", Summary = "Lists binds",
                Examples = new[] { "binds" },
                Run = call =>
                {
                    call.End();
                    if (ConsoleBinds.All.Count == 0) call.Say("no binds (bind f5 \"spawn claimant\")");
                    foreach (KeyValuePair<Key, string> bind in ConsoleBinds.All)
                        call.Say($"{ConsoleBinds.Name(bind.Key),-12}{bind.Value}");
                },
            });

            ConsoleCommands.Add(new ConsoleCommand
            {
                Name = "help", Summary = "Lists commands, or shows one in full",
                Args = new[] { ConsoleArg.Command(optional: true) },
                Examples = new[] { "help", "help tp" },
                Run = Help,
            });

            ConsoleCommands.Add(new ConsoleCommand
            {
                Name = "clear", Summary = "Empties the log",
                Examples = new[] { "clear" },
                Run = call =>
                {
                    call.End();
                    DebugConsole.ClearLog();
                },
            });
        }

        // ============================================================
        // COMMANDS
        // ============================================================

        private static void Spawn(ConsoleCall call)
        {
            string name = call.Choice("kind", ConsoleCommands.SpawnNames);
            ConsoleSpawnKind kind = ConsoleCommands.FindSpawn(name);
            Vector3 at = call.PositionOrCrosshair();
            string made = kind.Spawn(call, at, -call.Ahead);   // facing you
            call.End();
            call.Say($"spawned {made} at {Show(at)}");
        }

        private static void Teleport(ConsoleCall call)
        {
            List<IConsoleTarget> targets = call.Targets();
            Vector3 to;
            IConsoleTarget destination = null;
            if (call.NextIsPosition) to = call.Position();
            else
            {
                List<IConsoleTarget> picked = ConsoleTargets.Select(call.Next("a position or target"), call);
                if (picked.Count != 1) throw new ConsoleError($"the destination has to be exactly one thing (it picked {picked.Count})");
                destination = picked[0];
                to = destination.TargetArrival;
            }
            call.End();
            Act(call, targets, t => t == destination ? TargetResult.Skip("it's the destination") : t.Teleport(to),
                $" to {Show(to)}");
        }

        private static void Bind(ConsoleCall call)
        {
            Key key = ConsoleBinds.Parse(call.Next("key"));
            var words = new List<string>();
            while (call.More) words.Add(call.Next("command"));
            if (words.Count == 0) throw new ConsoleError($"missing the command to run ({call.Command.Usage})");
            string command = string.Join(" ", words);   // quoted (one word) or not

            string first = ConsoleCall.Split(command)[0];
            if (ConsoleCommands.Find(first) == null)
            {
                string close = ConsoleCommands.Closest(first, ConsoleCommands.Names);
                throw new ConsoleError($"unknown command '{first}'" + (close != null ? $" (did you mean {close}?)" : ""));
            }

            string old = ConsoleBinds.Set(key, command);
            call.Say($"{ConsoleBinds.Name(key)} runs: {command}" + (old != null ? $"  (was: {old})" : ""));
        }

        private static void Help(ConsoleCall call)
        {
            if (!call.More)
            {
                call.Say("Commands (help <command> for one in full):");
                foreach (ConsoleCommand c in ConsoleCommands.All) call.Say($"  {c.Usage,-44} {c.Summary}");
                return;
            }
            string name = call.Choice("command", ConsoleCommands.Names);
            call.End();
            ConsoleCommand command = ConsoleCommands.Find(name);
            call.Say(command.Usage);
            call.Say($"  {command.Summary}." + (command.OnHost ? " Runs on the host." : " Runs on your machine."));
            if (!string.IsNullOrEmpty(command.Details)) call.Say("  " + command.Details);
            if (command.LiveDetails != null)
                foreach (string line in command.LiveDetails()) call.Say("  " + line);
            foreach (string example in command.Examples) call.Say("    " + example);
        }

        // ============================================================
        // ACTIONS ON TARGETS
        // ============================================================

        private static void AddAction(string name, string summary, string details, string[] examples,
                                      Func<IConsoleTarget, TargetResult> act)
        {
            ConsoleCommands.Add(new ConsoleCommand
            {
                Name = name, OnHost = true, Summary = summary, Details = details, Examples = examples,
                Args = new[] { ConsoleArg.Targets() },
                Run = call =>
                {
                    List<IConsoleTarget> targets = call.Targets();
                    call.End();
                    Act(call, targets, act);
                },
            });
        }

        /// <summary>
        /// Each target does its part; one line sums it up: "killed 4 claimants, wrecked 1 vehicle; skipped 2 players
        /// (already dead)". Nothing done at all: an error giving why.
        /// </summary>
        private static void Act(ConsoleCall call, List<IConsoleTarget> targets, Func<IConsoleTarget, TargetResult> act,
                                string suffix = "")
        {
            var done = new List<(string Text, string Type, int Count)>();
            var skipped = new List<(string Text, string Type, int Count)>();
            foreach (IConsoleTarget target in targets)
            {
                TargetResult result = act(target);
                Tally(result.Done ? done : skipped, result.Text, target.TargetType);
            }

            if (done.Count == 0)
                throw new ConsoleError(string.Join("; ", skipped.Select(s => s.Text).Distinct()));

            string line = Describe(done, verbFirst: true) + suffix;
            if (skipped.Count > 0) line += "; skipped " + Describe(skipped, verbFirst: false);
            call.Say(line);
        }

        private static void Tally(List<(string Text, string Type, int Count)> list, string text, string type)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Text != text || list[i].Type != type) continue;
                list[i] = (text, type, list[i].Count + 1);
                return;
            }
            list.Add((text, type, 1));
        }

        /// <summary>Done: "killed 4 claimants, wrecked 1 vehicle". Skipped: "2 claimants (already dead)".</summary>
        private static string Describe(List<(string Text, string Type, int Count)> list, bool verbFirst)
        {
            var parts = new List<string>();
            foreach (string text in list.Select(e => e.Text).Distinct())
            {
                string counts = string.Join(", ", list.Where(e => e.Text == text).Select(e => ConsoleTypes.Count(e.Type, e.Count)));
                parts.Add(verbFirst ? $"{text} {counts}" : $"{counts} ({text})");
            }
            return string.Join(verbFirst ? ", " : "; ", parts);
        }

        /// <summary>(12.0, 3.5, -40.2)</summary>
        public static string Show(Vector3 v) => $"({ConsoleCall.Show(Mathf.Round(v.x * 10f) / 10f)}, " +
                                                $"{ConsoleCall.Show(Mathf.Round(v.y * 10f) / 10f)}, " +
                                                $"{ConsoleCall.Show(Mathf.Round(v.z * 10f) / 10f)})";
    }
}
