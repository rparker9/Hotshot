using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Hotshot.Core
{
    /// <summary>
    /// The debug console (` to open, ` or Esc to close): type a command, see what it did. Commands are in
    /// ConsoleCommands; how to use them is in the "Hotshot console commands" doc.
    ///  - Enter runs the line (the console stays open); Tab completes from the suggestions (again: the next one);
    ///    ↑/↓ step through history (kept between sessions); PgUp/PgDn or the wheel scroll the log.
    ///  - While it's open the cursor is free and gameplay input stops (MenuFocus), so it's also how you click the
    ///    debug overlay's chips, tags and buttons. The overlay's chips move below it.
    ///  - Commands that change the game run on the host; typed on a client they're sent there (ConsoleNet) and the
    ///    host's reply prints here.
    ///  - Binds (ConsoleBinds) run their command when their key is pressed with the console closed.
    /// Starts itself in the editor and debug builds; nothing to set up.
    /// </summary>
    public sealed class DebugConsole : MonoBehaviour
    {
        private const Key ToggleKey = Key.Backquote;
        private const string InputName = "HotshotConsoleInput";
        private const string HistoryPref = "Hotshot.Console.History";
        private const int MostHistory = 50, MostLog = 400, MostSuggestions = 8;
        private const float LineHeight = 17f, InputHeight = 24f;
        private const float OverlayPanel = 330f + 30f;   // leave the overlay's panel (right) uncovered

        private static DebugConsole _instance;

        /// <summary>The console is open (the overlay leaves typed keys alone, binds wait).</summary>
        public static bool IsOpen { get; private set; }

        /// <summary>Where it's drawn while open (GUI space), so the overlay can sit below it.</summary>
        public static Rect Area { get; private set; }

        /// <summary>Empty the log (the clear command).</summary>
        public static void ClearLog()
        {
            if (_instance == null) return;
            _instance._log.Clear();
            _instance._scrollBack = 0;
        }

#if UNITY_EDITOR || DEBUG
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            var go = new GameObject("[Debug] Console");
            DontDestroyOnLoad(go);
            go.AddComponent<DebugConsole>();
        }
#endif

        private readonly List<(string Text, Color Colour)> _log = new();
        private readonly List<string> _history = new();
        private int _historyIndex = -1;   // -1: not stepping through history
        private int _scrollBack;          // lines scrolled up from the newest
        private string _input = "";
        private bool _ownsFocus, _focusNext, _caretToEnd;

        // Tab: pressing it again moves to the next suggestion of the same list.
        private List<string> _cycle;
        private int _cycleIndex;
        private string _cycleBase, _cycleResult;

        private GUIStyle _line, _rich, _field;

        private void Awake()
        {
            _instance = this;
            foreach (string line in PlayerPrefs.GetString(HistoryPref, "").Split('\n'))
                if (line.Length > 0) _history.Add(line);
            Add("help lists the commands · Tab completes · ↑ ↓ history", DebugStyle.Dim);
        }

        private void OnEnable()
        {
            MenuFocus.Changed += OnFocusChanged;
            ConsoleNet.Replied += Print;
        }

        private void OnDisable()
        {
            MenuFocus.Changed -= OnFocusChanged;
            ConsoleNet.Replied -= Print;
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
                IsOpen = false;
            }
        }

        /// <summary>Something else closed the focus (Esc through the player's input): close with it.</summary>
        private void OnFocusChanged(bool open)
        {
            if (!open && IsOpen) Close();
        }

        private void Update()
        {
            ConsoleNet.Tick();
            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            // Open, Shift with it types a ~ (positions) instead of closing.
            if (kb[ToggleKey].wasPressedThisFrame && !(IsOpen && kb.shiftKey.isPressed))
            {
                if (IsOpen) Close();
                else Open();
                return;
            }
            if (IsOpen)
            {
                if (kb.escapeKey.wasPressedThisFrame) Close();   // when nothing else took Esc (no player yet)
                return;
            }
            if (MenuFocus.IsOpen || GamePause.IsPaused) return;

            // A copy: a bound command may change the binds.
            foreach (KeyValuePair<Key, string> bind in new List<KeyValuePair<Key, string>>(ConsoleBinds.All))
                if (kb[bind.Key].wasPressedThisFrame) Submit(bind.Value, bind.Key);
        }

        private void Open()
        {
            IsOpen = true;
            _ownsFocus = !MenuFocus.IsOpen;   // another menu may already have it
            if (_ownsFocus) MenuFocus.Set(true);
            _focusNext = true;
            _historyIndex = -1;
        }

        private void Close()
        {
            IsOpen = false;
            Area = Rect.zero;
            if (_ownsFocus && MenuFocus.IsOpen) MenuFocus.Set(false);
            _ownsFocus = false;
        }

        // ============================================================
        // RUNNING
        // ============================================================

        /// <summary>Run a line: here, or on the host if it changes the game and we're a client.</summary>
        private void Submit(string line, Key? bind = null)
        {
            line = line.Trim();
            if (line.Length == 0) return;
            Add(bind.HasValue ? $"[{ConsoleBinds.Name(bind.Value)}] {line}" : $"> {line}", DebugStyle.Dim);
            if (!bind.HasValue) Remember(line);
            _scrollBack = 0;

            ConsoleCommand command = null;
            try
            {
                List<string> words = ConsoleCall.Split(line);
                if (words.Count > 0) command = ConsoleCommands.Find(words[0]);
            }
            catch (ConsoleError) { }   // the runner reports it

            ConsoleView view = ConsoleView.Capture();
            NetworkManager net = NetworkManager.Singleton;
            if (command != null && command.OnHost && net != null && net.IsListening && !net.IsServer)
            {
                if (!ConsoleNet.SendToHost(line, view, out string why)) Print(Error($"{command.Name}: {why}"));
                return;   // the host's reply prints when it arrives
            }

            var output = new ConsoleOutput();
            ConsoleRunner.Run(line, view, ConsoleTargets.LocalPlayer(), output);
            Print(output);
        }

        private static ConsoleOutput Error(string text)
        {
            var output = new ConsoleOutput();
            output.Error(text);
            return output;
        }

        private void Print(ConsoleOutput output)
        {
            foreach ((ConsoleOutput.Level level, string text) in output.Lines)
            {
                Add(text, level switch
                {
                    ConsoleOutput.Level.Warn => DebugStyle.Warn,
                    ConsoleOutput.Level.Error => DebugStyle.Bad,
                    ConsoleOutput.Level.Echo => DebugStyle.Dim,
                    _ => DebugStyle.Text,
                });
                // A bind with the console closed: don't let a failure go unseen.
                if (!IsOpen && level is ConsoleOutput.Level.Warn or ConsoleOutput.Level.Error)
                    Debug.LogWarning($"[DebugConsole] {text}");
            }
        }

        private void Add(string text, Color colour)
        {
            foreach (string line in text.Split('\n')) _log.Add((line, colour));
            if (_log.Count > MostLog) _log.RemoveRange(0, _log.Count - MostLog);
        }

        private void Remember(string line)
        {
            _historyIndex = -1;
            if (_history.Count > 0 && _history[^1] == line) return;
            _history.Add(line);
            if (_history.Count > MostHistory) _history.RemoveAt(0);
            PlayerPrefs.SetString(HistoryPref, string.Join("\n", _history));
        }

        private void StepHistory(int step)
        {
            if (_history.Count == 0) return;
            if (step < 0) _historyIndex = _historyIndex < 0 ? _history.Count - 1 : Mathf.Max(0, _historyIndex - 1);
            else if (_historyIndex >= 0) _historyIndex++;
            else return;

            if (_historyIndex >= _history.Count)
            {
                _historyIndex = -1;
                SetInput("");
            }
            else SetInput(_history[_historyIndex]);
        }

        private void SetInput(string text)
        {
            _input = text;
            _caretToEnd = true;
        }

        // ============================================================
        // SUGGESTIONS
        // ============================================================

        /// <summary>
        /// What can come next: the command's usage with the argument being typed picked out, the words that fit
        /// it (starting with what's typed so far), and where that word starts in the line.
        /// </summary>
        private static void Suggest(string text, out string usage, out List<string> options, out int start)
        {
            usage = "";
            options = new List<string>();
            start = text.LastIndexOf(' ') + 1;
            string current = text.Substring(start);

            bool inQuote = text.Split('"').Length % 2 == 0;   // an odd number of quotes
            List<string> before;
            try { before = ConsoleCall.Split(text.Substring(0, start)); }
            catch (ConsoleError) { before = null; }

            if (before == null || before.Count == 0)
            {
                if (inQuote) return;
                foreach (string name in ConsoleCommands.Names) if (Starts(name, current)) options.Add(name);
                ConsoleCommand typed = ConsoleCommands.Find(current);
                if (typed != null) usage = $"{typed.Usage}   <color=#9AA3AD>{typed.Summary}</color>";
                return;
            }

            ConsoleCommand command = ConsoleCommands.Find(before[0]);
            if (command == null)
            {
                usage = $"<color=#FF6B5E>unknown command '{before[0]}'</color>";
                return;
            }

            // Which argument the current word belongs to.
            int at = before.Count;   // the current word's index in the line (0 = the command)
            int word = 1, arg = -1;
            for (int i = 0; i < command.Args.Length; i++)
            {
                string first = word < before.Count ? before[word] : word == at ? current : "";
                int width = Width(command.Args[i], first);
                if (width == 0) continue;   // an optional position that wasn't given
                if (at < word + width)
                {
                    arg = i;
                    break;
                }
                word += width;
            }

            var shown = new System.Text.StringBuilder(command.Name);
            for (int i = 0; i < command.Args.Length; i++)
            {
                shown.Append(' ');
                shown.Append(i == arg ? $"<color=#F2B84A><b>{command.Args[i].Shown}</b></color>" : command.Args[i].Shown);
            }
            usage = shown.ToString();
            if (arg < 0 || inQuote) return;

            IEnumerable<string> words = command.Args[arg].Kind switch
            {
                ConsoleArgKind.Choice or ConsoleArgKind.Key => command.Args[arg].Choices?.Invoke(),
                ConsoleArgKind.Targets or ConsoleArgKind.TargetOrPosition => ConsoleBuiltins.Selectors,
                ConsoleArgKind.Command => ConsoleCommands.Names,
                _ => null,
            };
            if (words == null) return;
            foreach (string w in words) if (Starts(w, current)) options.Add(w);
        }

        /// <summary>How many words an argument takes, given its first. Nothing typed yet: this is the one being typed.</summary>
        private static int Width(ConsoleArg arg, string first)
        {
            switch (arg.Kind)
            {
                case ConsoleArgKind.Position:
                    if (first.Length == 0) return 1;
                    return IsCoordinate(first) ? 3 : arg.Optional ? 0 : 3;
                case ConsoleArgKind.TargetOrPosition:
                    return first.StartsWith("@") || first.Length == 0 ? 1 : 3;
                case ConsoleArgKind.Text:
                    return 1000;   // the rest of the line
                default:
                    return 1;
            }
        }

        private static bool IsCoordinate(string word) =>
            word[0] == '~' || word[0] == '^' || word[0] == '-' || word[0] == '.' || char.IsDigit(word[0]);

        private static bool Starts(string option, string typed) =>
            option.StartsWith(typed, StringComparison.OrdinalIgnoreCase);

        /// <summary>Tab: the word being typed becomes the first suggestion; Tab again, the next.</summary>
        private void Complete()
        {
            if (_cycle != null && _input == _cycleResult && _cycle.Count > 0)
                _cycleIndex = (_cycleIndex + 1) % _cycle.Count;
            else
            {
                Suggest(_input, out _, out List<string> options, out int start);
                if (options.Count == 0) return;
                _cycle = options;
                _cycleIndex = 0;
                _cycleBase = _input.Substring(0, start);
            }
            _cycleResult = _cycleBase + _cycle[_cycleIndex];
            SetInput(_cycleResult);
        }

        // ============================================================
        // DRAWING
        // ============================================================

        private void OnGUI()
        {
            if (!IsOpen) return;
            DebugStyle.Ensure();
            EnsureStyles();
            GUI.depth = -1;   // over the overlay
            Keys(Event.current);

            float width = Mathf.Max(360f, Screen.width - OverlayPanel);
            float logHeight = Mathf.Max(6f * LineHeight, Mathf.Floor(Screen.height * 0.3f / LineHeight) * LineHeight);
            float suggestHeight = (MostSuggestions + 1) * LineHeight + 4f;
            var area = new Rect(10f, 10f, width, logHeight + InputHeight + suggestHeight + 22f);
            Area = area;
            DebugStyle.Fill(area, DebugStyle.PanelBack);
            DebugStyle.Outline(area, DebugStyle.Edge);

            var logRect = new Rect(area.x + 10f, area.y + 6f, area.width - 20f, logHeight);
            DrawLog(logRect);

            var inputRect = new Rect(area.x + 8f, logRect.yMax + 4f, area.width - 16f, InputHeight);
            GUI.SetNextControlName(InputName);
            string typed = GUI.TextField(inputRect, _input, _field);
            typed = typed.Replace("`", "").Replace("\t", "");
            if (typed != _input) _input = typed;

            bool focused = GUI.GetNameOfFocusedControl() == InputName;
            if (_focusNext || !focused)
            {
                GUI.FocusControl(InputName);
                _focusNext = false;
            }
            else if (_caretToEnd)
            {
                var editor = (TextEditor)GUIUtility.GetStateObject(typeof(TextEditor), GUIUtility.keyboardControl);
                editor.text = _input;
                editor.MoveTextEnd();
                _caretToEnd = false;
            }

            DrawSuggestions(new Rect(area.x + 10f, inputRect.yMax + 6f, area.width - 20f, suggestHeight));
        }

        /// <summary>The keys the text field mustn't get: run, complete, history, scroll, and the console's own key.</summary>
        private void Keys(Event e)
        {
            if (e.type != EventType.KeyDown) return;
            if ((e.keyCode == KeyCode.BackQuote && !e.shift) || e.character == '`' || e.character == '\t' || e.character == '\n')
            {
                e.Use();
                return;
            }
            switch (e.keyCode)
            {
                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                    string line = _input;
                    SetInput("");
                    Submit(line);
                    break;
                case KeyCode.Tab: Complete(); break;
                case KeyCode.UpArrow: StepHistory(-1); break;
                case KeyCode.DownArrow: StepHistory(+1); break;
                case KeyCode.PageUp: _scrollBack += 5; break;
                case KeyCode.PageDown: _scrollBack = Mathf.Max(0, _scrollBack - 5); break;
                case KeyCode.Escape: break;   // closing is the input's (MenuFocus) or Update's
                default: return;
            }
            e.Use();
        }

        private void DrawLog(Rect rect)
        {
            Event e = Event.current;
            if (e.type == EventType.ScrollWheel && rect.Contains(e.mousePosition))
            {
                _scrollBack = Mathf.Max(0, _scrollBack - Mathf.RoundToInt(e.delta.y));
                e.Use();
            }

            int visible = Mathf.FloorToInt(rect.height / LineHeight);
            _scrollBack = Mathf.Clamp(_scrollBack, 0, Mathf.Max(0, _log.Count - visible));
            int first = Mathf.Max(0, _log.Count - visible - _scrollBack);
            int last = Mathf.Min(_log.Count, first + visible);
            float y = rect.yMax - (last - first) * LineHeight;   // newest at the bottom
            for (int i = first; i < last; i++, y += LineHeight)
            {
                _line.normal.textColor = _log[i].Colour;
                GUI.Label(new Rect(rect.x, y, rect.width, LineHeight), _log[i].Text, _line);
            }
            if (_scrollBack > 0)
            {
                _line.normal.textColor = DebugStyle.Warn;
                var note = new Rect(rect.xMax - 220f, rect.y, 220f, LineHeight);
                DebugStyle.Fill(note, DebugStyle.PanelBack);
                GUI.Label(note, $"↑ {_scrollBack} lines back (PgDn)", _line);
            }
        }

        private void DrawSuggestions(Rect rect)
        {
            Suggest(_input, out string usage, out List<string> options, out _);
            float y = rect.y;
            if (usage.Length > 0)
            {
                GUI.Label(new Rect(rect.x, y, rect.width, LineHeight), usage, _rich);
                y += LineHeight;
            }
            for (int i = 0; i < options.Count && i < MostSuggestions; i++, y += LineHeight)
            {
                bool next = _cycle != null && _input == _cycleResult ? options[i] == _cycle[(_cycleIndex + 1) % _cycle.Count] : i == 0;
                _line.normal.textColor = next ? DebugStyle.Text : DebugStyle.Dim;
                string more = i == MostSuggestions - 1 && options.Count > MostSuggestions ? $"   (+{options.Count - MostSuggestions} more)" : "";
                GUI.Label(new Rect(rect.x, y, rect.width, LineHeight), (next ? "Tab  " : "     ") + options[i] + more, _line);
            }
        }

        private void EnsureStyles()
        {
            if (_line != null && _line.font != null) return;
            _line = new GUIStyle(DebugStyle.Value) { wordWrap = false, clipping = TextClipping.Clip };
            _rich = new GUIStyle(_line) { richText = true };
            _rich.normal.textColor = DebugStyle.Text;
            _field = new GUIStyle(GUI.skin.textField)
            {
                font = DebugStyle.Value.font, fontSize = 13, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(8, 8, 3, 3),
            };
        }
    }
}
