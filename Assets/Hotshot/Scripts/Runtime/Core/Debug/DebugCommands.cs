using System;
using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.Core
{
    /// <summary>
    /// Every debug action in the game, in one place: systems register their own (where they live), and the debug menu
    /// (DebugMenu, ` to open) shows them grouped by system. Nothing here knows about any system.
    ///
    ///   DebugCommands.Add(this, "Claimants", "Spawn beside", SpawnBeside, hostOnly: true);
    ///   DebugCommands.AddSlider(this, "Claimants", "Spawn biomass", () => biomass, v => biomass = v, 3f, 107f);
    ///
    /// Owner: a command goes away with its owner (a destroyed object), or pass null for one that lasts the session.
    /// Host-only commands are greyed out on a client. Any command can be pinned to a spare F key in the menu, to fire
    /// it with the menu closed; pins are remembered between sessions.
    /// </summary>
    public static class DebugCommands
    {
        public sealed class Command
        {
            public string Group, Name;
            public Action Run;
            public bool HostOnly;
            internal UnityEngine.Object Owner;
            internal bool HasOwner;
            public string Id => Group + "/" + Name;
            internal bool Alive => !HasOwner || Owner != null;
        }

        public sealed class Slider
        {
            public string Group, Name;
            public Func<float> Get;
            public Action<float> Set;
            public float Min, Max;
            internal UnityEngine.Object Owner;
            internal bool HasOwner;
            internal bool Alive => !HasOwner || Owner != null;
        }

        private static readonly List<Command> _commands = new();
        private static readonly List<Slider> _sliders = new();

        public static IReadOnlyList<Command> Commands { get { Prune(); return _commands; } }
        public static IReadOnlyList<Slider> Sliders { get { Prune(); return _sliders; } }

        /// <summary>Add a command. One with the same group and name replaces the old one.</summary>
        public static void Add(UnityEngine.Object owner, string group, string name, Action run, bool hostOnly = false)
        {
            _commands.RemoveAll(c => c.Group == group && c.Name == name);
            _commands.Add(new Command
            {
                Group = group, Name = name, Run = run, HostOnly = hostOnly, Owner = owner, HasOwner = owner != null,
            });
        }

        /// <summary>Add a slider. One with the same group and name replaces the old one.</summary>
        public static void AddSlider(UnityEngine.Object owner, string group, string name, Func<float> get, Action<float> set,
                                     float min, float max)
        {
            _sliders.RemoveAll(s => s.Group == group && s.Name == name);
            _sliders.Add(new Slider
            {
                Group = group, Name = name, Get = get, Set = set, Min = min, Max = max, Owner = owner, HasOwner = owner != null,
            });
        }

        /// <summary>Remove everything this owner added (it's also dropped on its own once the owner is destroyed).</summary>
        public static void RemoveAll(UnityEngine.Object owner)
        {
            _commands.RemoveAll(c => c.HasOwner && c.Owner == owner);
            _sliders.RemoveAll(s => s.HasOwner && s.Owner == owner);
        }

        /// <summary>Run a command, catching what it throws so one broken command doesn't take the menu with it.</summary>
        public static void Run(Command command)
        {
            try { command.Run(); }
            catch (Exception e) { Debug.LogException(e); }
        }

        private static void Prune()
        {
            _commands.RemoveAll(c => !c.Alive);
            _sliders.RemoveAll(s => !s.Alive);
        }

        // Statics survive Play Mode when domain reload is off; start each session clean.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _commands.Clear();
            _sliders.Clear();
        }
    }
}
