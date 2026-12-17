using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Hotshot.Core
{
    /// <summary>
    /// Keys that run a console command while the console is closed (bind f5 "spawn claimant"). Kept on this machine
    /// between sessions (PlayerPrefs). Only keys the game doesn't use: F1 to F12 but F3 (the overlay), and the number pad.
    /// </summary>
    public static class ConsoleBinds
    {
        private const string Pref = "Hotshot.Console.Binds";

        private static readonly Key[] Bindable =
        {
            Key.F1, Key.F2, Key.F4, Key.F5, Key.F6, Key.F7, Key.F8, Key.F9, Key.F10, Key.F11, Key.F12,
            Key.Numpad0, Key.Numpad1, Key.Numpad2, Key.Numpad3, Key.Numpad4, Key.Numpad5, Key.Numpad6, Key.Numpad7,
            Key.Numpad8, Key.Numpad9, Key.NumpadPlus, Key.NumpadMinus, Key.NumpadMultiply, Key.NumpadDivide,
            Key.NumpadPeriod, Key.NumpadEnter,
        };

        private static readonly SortedDictionary<Key, string> _binds = new();
        private static bool _loaded;

        /// <summary>Every bind, by key.</summary>
        public static IReadOnlyDictionary<Key, string> All
        {
            get
            {
                Load();
                return _binds;
            }
        }

        /// <summary>The keys that can be bound, as typed: f1, numpad5...</summary>
        public static IEnumerable<string> KeyNames
        {
            get { foreach (Key key in Bindable) yield return Name(key); }
        }

        public static string Name(Key key) => key.ToString().ToLowerInvariant();

        /// <summary>A bindable key from what was typed, else why not.</summary>
        public static Key Parse(string word)
        {
            string w = word.ToLowerInvariant();
            foreach (Key key in Bindable)
                if (Name(key) == w) return key;
            if (w == "f3") throw new ConsoleError("f3 is the debug overlay's key: use F1 to F12 (not F3) or the number pad");
            throw new ConsoleError($"'{word}' can't be bound: use F1 to F12 (not F3) or the number pad (numpad0 to numpad9, " +
                                   "numpadplus, numpadminus, numpadmultiply, numpaddivide, numpadperiod, numpadenter)");
        }

        /// <summary>Bind a key; returns what it ran before, or null.</summary>
        public static string Set(Key key, string command)
        {
            Load();
            _binds.TryGetValue(key, out string old);
            _binds[key] = command;
            Save();
            return old;
        }

        public static bool Remove(Key key)
        {
            Load();
            bool had = _binds.Remove(key);
            if (had) Save();
            return had;
        }

        public static int RemoveAll()
        {
            Load();
            int n = _binds.Count;
            _binds.Clear();
            Save();
            return n;
        }

        private static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            _binds.Clear();
            foreach (string line in PlayerPrefs.GetString(Pref, "").Split('\n'))
            {
                int tab = line.IndexOf('\t');
                if (tab <= 0) continue;
                if (System.Enum.TryParse(line.Substring(0, tab), out Key key) && System.Array.IndexOf(Bindable, key) >= 0)
                    _binds[key] = line.Substring(tab + 1);
                else
                    Debug.LogWarning($"[ConsoleBinds] Dropped a saved bind for '{line.Substring(0, tab)}': not a bindable key.");
            }
        }

        private static void Save()
        {
            var text = new StringBuilder();
            foreach (KeyValuePair<Key, string> bind in _binds) text.Append(bind.Key).Append('\t').Append(bind.Value).Append('\n');
            PlayerPrefs.SetString(Pref, text.ToString());
            PlayerPrefs.Save();
        }

        // Reload from PlayerPrefs in each Play session (statics survive when domain reload is off).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _loaded = false;
    }
}
