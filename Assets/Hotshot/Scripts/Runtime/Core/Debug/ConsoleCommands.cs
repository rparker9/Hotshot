using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Hotshot.Core
{
    /// <summary>How an argument is read, for suggestions and the highlighted usage. Parsing itself is ConsoleCall's.</summary>
    public enum ConsoleArgKind
    {
        Choice,              // one word from a list (claimant | npc | food)
        Targets,             // a selector: @s @p @l @e[type=…]
        Position,            // x y z (three words)
        TargetOrPosition,    // a selector (one word) or x y z
        Number,
        Key,                 // a bindable key
        Command,             // a command's name
        Text,                // quoted text (a whole command)
    }

    /// <summary>One argument of a command: its label in the usage line, how it's read, and whether it can be left out.</summary>
    public sealed class ConsoleArg
    {
        public string Label;
        public ConsoleArgKind Kind;
        public bool Optional;
        /// <summary>Choice and Key: the words it takes. Asked each time (spawn kinds can be added later).</summary>
        public Func<IEnumerable<string>> Choices;

        public static ConsoleArg Choice(string label, Func<IEnumerable<string>> choices, bool optional = false) =>
            new() { Label = label, Kind = ConsoleArgKind.Choice, Choices = choices, Optional = optional };
        public static ConsoleArg Targets(string label = "targets") => new() { Label = label, Kind = ConsoleArgKind.Targets };
        public static ConsoleArg Position(bool optional) => new() { Label = "x y z", Kind = ConsoleArgKind.Position, Optional = optional };
        public static ConsoleArg TargetOrPosition() => new() { Label = "x y z | target", Kind = ConsoleArgKind.TargetOrPosition };
        public static ConsoleArg Number(string label, bool optional) => new() { Label = label, Kind = ConsoleArgKind.Number, Optional = optional };
        public static ConsoleArg Key(string label, Func<IEnumerable<string>> keys) => new() { Label = label, Kind = ConsoleArgKind.Key, Choices = keys };
        public static ConsoleArg Command(bool optional) => new() { Label = "command", Kind = ConsoleArgKind.Command, Optional = optional };
        public static ConsoleArg Text(string label) => new() { Label = label, Kind = ConsoleArgKind.Text };

        /// <summary>As the usage line shows it: &lt;targets&gt;, [x y z], &lt;claimant | npc | food&gt;.</summary>
        public string Shown => Optional ? $"[{Label}]" : $"<{Label}>";
    }

    /// <summary>A console command: its name, how it's written, what it does, and the code that does it.</summary>
    public sealed class ConsoleCommand
    {
        public string Name;
        public string Summary;
        public ConsoleArg[] Args = Array.Empty<ConsoleArg>();
        /// <summary>For `help name`: more about it, and examples, one per line.</summary>
        public string Details;
        /// <summary>More lines for `help name`, read when it's asked: for values that live in an asset.</summary>
        public Func<IEnumerable<string>> LiveDetails;
        public string[] Examples = Array.Empty<string>();
        /// <summary>It changes the game, so it runs on the host (typed on a client, it's sent there).</summary>
        public bool OnHost;
        /// <summary>Reads its arguments from the call and does its work. Mistakes: throw ConsoleError.</summary>
        public Action<ConsoleCall> Run;

        /// <summary>spawn &lt;claimant | npc | food&gt; [x y z] [biomass]</summary>
        public string Usage
        {
            get
            {
                var text = new StringBuilder(Name);
                foreach (ConsoleArg arg in Args) text.Append(' ').Append(arg.Shown);
                return text.ToString();
            }
        }
    }

    /// <summary>Something spawn can make: `spawn claimant`. Its system adds it (ConsoleCommands.AddSpawn).</summary>
    public sealed class ConsoleSpawnKind
    {
        public string Name;
        /// <summary>
        /// HOST: make one at this spot (on the surface: lift it as it needs), facing this way (flat), reading any
        /// arguments of its own after the position. Returns what it made ("claimant, biomass 80").
        /// </summary>
        public Func<ConsoleCall, Vector3, Vector3, string> Spawn;
        /// <summary>Optional: a line about it for `help spawn`, read when it's asked.</summary>
        public Func<string> Details;
    }

    /// <summary>A mistake in what was typed (or something missing in the game): the command stops and says this.</summary>
    public sealed class ConsoleError : Exception
    {
        public ConsoleError(string message) : base(message) { }
    }

    /// <summary>
    /// Every console command. Core adds the built-in ones (ConsoleBuiltins); systems add what's theirs, e.g. the kinds
    /// spawn can make. Starts empty in each Play session.
    /// </summary>
    public static class ConsoleCommands
    {
        private static readonly SortedDictionary<string, ConsoleCommand> _commands = new();
        private static readonly SortedDictionary<string, ConsoleSpawnKind> _spawns = new();

        public static IEnumerable<ConsoleCommand> All => _commands.Values;
        public static IEnumerable<string> Names => _commands.Keys;
        public static IEnumerable<string> SpawnNames => _spawns.Keys;

        /// <summary>Add a command. One with the same name replaces it (with a warning: two systems shouldn't share one).</summary>
        public static void Add(ConsoleCommand command)
        {
            string name = command.Name.ToLowerInvariant();
            if (_commands.ContainsKey(name)) Debug.LogWarning($"[ConsoleCommands] '{name}' was added twice: the second replaces the first.");
            command.Name = name;
            _commands[name] = command;
        }

        public static ConsoleCommand Find(string name) =>
            name != null && _commands.TryGetValue(name.ToLowerInvariant(), out ConsoleCommand c) ? c : null;

        /// <summary>Add something spawn can make, with a line about it for `help spawn` if it needs one.</summary>
        public static void AddSpawn(string name, Func<ConsoleCall, Vector3, Vector3, string> spawn, Func<string> details = null)
        {
            name = name.ToLowerInvariant();
            if (_spawns.ContainsKey(name)) Debug.LogWarning($"[ConsoleCommands] spawn '{name}' was added twice: the second replaces the first.");
            _spawns[name] = new ConsoleSpawnKind { Name = name, Spawn = spawn, Details = details };
        }

        /// <summary>What each spawn kind says about itself, for `help spawn`.</summary>
        public static IEnumerable<string> SpawnDetails()
        {
            foreach (ConsoleSpawnKind kind in _spawns.Values)
                if (kind.Details != null) yield return $"{kind.Name}: {kind.Details()}";
        }

        public static ConsoleSpawnKind FindSpawn(string name) =>
            name != null && _spawns.TryGetValue(name.ToLowerInvariant(), out ConsoleSpawnKind k) ? k : null;

        /// <summary>The closest of these to a misspelt word (within two letters), or null: for "did you mean".</summary>
        public static string Closest(string word, IEnumerable<string> options)
        {
            string best = null;
            int bestDistance = 3;
            foreach (string option in options)
            {
                int d = Distance(word.ToLowerInvariant(), option);
                if (d < bestDistance) { bestDistance = d; best = option; }
            }
            return best;
        }

        /// <summary>"no type 'claimat' (did you mean claimant?)", or with the list when nothing's close.</summary>
        public static string NotOneOf(string what, string word, IEnumerable<string> options)
        {
            var list = new List<string>(options);
            string close = Closest(word, list);
            return close != null ? $"no {what} '{word}' (did you mean {close}?)" : $"no {what} '{word}' ({string.Join(", ", list)})";
        }

        private static int Distance(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
                for (int j = 1; j <= b.Length; j++)
                    d[i, j] = Mathf.Min(Mathf.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return d[a.Length, b.Length];
        }

        // Statics survive Play Mode when domain reload is off; start each session clean (ConsoleBuiltins adds its own back).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _commands.Clear();
            _spawns.Clear();
        }
    }
}
