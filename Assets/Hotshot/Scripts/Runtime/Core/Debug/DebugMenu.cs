using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Hotshot.Core
{
    /// <summary>
    /// The debug menu: every DebugCommands command and slider, grouped by system. ` (backquote) opens and closes it, so
    /// does Esc. While it's open the mouse is free and gameplay input stops (MenuFocus); the game carries on.
    ///
    /// Pin: the button beside a command gives it the next spare key (F5 to F12), which fires it with the menu closed.
    /// Click it again to unpin. Pins are kept between sessions (PlayerPrefs).
    ///
    /// Starts itself in the editor and debug builds; nothing to set up.
    /// </summary>
    public sealed class DebugMenu : MonoBehaviour
    {
        private const Key ToggleKey = Key.Backquote;
        private static readonly Key[] PinKeys = { Key.F5, Key.F6, Key.F7, Key.F8, Key.F9, Key.F10, Key.F11, Key.F12 };
        private const string PinPrefix = "Hotshot.DebugPin.";

        private bool _open, _ownsFocus;
        private Vector2 _scroll;
        private GUIStyle _header;

#if UNITY_EDITOR || DEBUG
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            var go = new GameObject("[Debug] Menu");
            DontDestroyOnLoad(go);
            go.AddComponent<DebugMenu>();
        }
#endif

        private void OnEnable() => MenuFocus.Changed += OnFocusChanged;
        private void OnDisable() => MenuFocus.Changed -= OnFocusChanged;

        /// <summary>Something else closed the focus (Esc through the player's input): close with it.</summary>
        private void OnFocusChanged(bool open)
        {
            if (!open && _open) Close();
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return;
            if (kb[ToggleKey].wasPressedThisFrame)
            {
                if (_open) Close();
                else Open();
                return;
            }
            if (_open) return;

            // A copy: a command may add or remove commands.
            foreach (DebugCommands.Command command in new List<DebugCommands.Command>(DebugCommands.Commands))
            {
                Key? pin = PinOf(command);
                if (pin.HasValue && kb[pin.Value].wasPressedThisFrame) TryRun(command);
            }
        }

        private void Open()
        {
            _open = true;
            _ownsFocus = !MenuFocus.IsOpen;   // another menu (the gun locker) may already have it
            if (_ownsFocus) MenuFocus.Set(true);
        }

        private void Close()
        {
            _open = false;
            if (_ownsFocus && MenuFocus.IsOpen) MenuFocus.Set(false);
            _ownsFocus = false;
        }

        private static bool IsHost
        {
            get
            {
                NetworkManager net = NetworkManager.Singleton;
                return net != null && net.IsListening && net.IsServer;
            }
        }

        private static void TryRun(DebugCommands.Command command)
        {
            if (command.HostOnly && !IsHost)
            {
                Debug.LogWarning($"[DebugMenu] '{command.Id}' is host only: start as host.");
                return;
            }
            DebugCommands.Run(command);
        }

        // ============================================================
        // PINS
        // ============================================================

        private static Key? PinOf(DebugCommands.Command command)
        {
            string saved = PlayerPrefs.GetString(PinPrefix + command.Id, "");
            return saved.Length > 0 && System.Enum.TryParse(saved, out Key key) ? (Key?)key : null;
        }

        private static void TogglePin(DebugCommands.Command command)
        {
            if (PinOf(command).HasValue)
            {
                PlayerPrefs.DeleteKey(PinPrefix + command.Id);
                return;
            }

            var taken = new HashSet<Key>();
            foreach (DebugCommands.Command other in DebugCommands.Commands)
            {
                Key? pin = PinOf(other);
                if (pin.HasValue) taken.Add(pin.Value);
            }
            foreach (Key key in PinKeys)
            {
                if (taken.Contains(key)) continue;
                PlayerPrefs.SetString(PinPrefix + command.Id, key.ToString());
                return;
            }
            Debug.LogWarning("[DebugMenu] Every pin key is taken (F5 to F12): unpin one first.");
        }

        // ============================================================
        // DRAWING
        // ============================================================

        private void OnGUI()
        {
            if (!_open) return;
            _header ??= new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };

            GUILayout.BeginArea(new Rect(10, 10, 360, Screen.height - 20), GUI.skin.box);
            GUILayout.Label("DEBUG   ` or Esc to close   pins (F5-F12) work with the menu closed", _header);
            _scroll = GUILayout.BeginScrollView(_scroll);

            // Copies: a command may add or remove commands.
            var commands = new List<DebugCommands.Command>(DebugCommands.Commands);
            var sliders = new List<DebugCommands.Slider>(DebugCommands.Sliders);
            var groups = new List<string>();
            foreach (DebugCommands.Command c in commands) if (!groups.Contains(c.Group)) groups.Add(c.Group);
            foreach (DebugCommands.Slider s in sliders) if (!groups.Contains(s.Group)) groups.Add(s.Group);

            bool host = IsHost;
            foreach (string group in groups)
            {
                GUILayout.Space(6);
                GUILayout.Label(group.ToUpperInvariant(), _header);

                foreach (DebugCommands.Slider slider in sliders)
                {
                    if (slider.Group != group) continue;
                    float value = slider.Get();
                    GUILayout.Label($"{slider.Name}: {value:0.##}");
                    float next = GUILayout.HorizontalSlider(value, slider.Min, slider.Max);
                    if (!Mathf.Approximately(next, value)) slider.Set(next);
                }

                foreach (DebugCommands.Command command in commands)
                {
                    if (command.Group != group) continue;
                    GUILayout.BeginHorizontal();
                    GUI.enabled = !command.HostOnly || host;
                    if (GUILayout.Button(command.HostOnly && !host ? command.Name + " (host)" : command.Name)) TryRun(command);
                    GUI.enabled = true;
                    Key? pin = PinOf(command);
                    if (GUILayout.Button(pin.HasValue ? pin.Value.ToString() : "pin", GUILayout.Width(44))) TogglePin(command);
                    GUILayout.EndHorizontal();
                }
            }

            if (groups.Count == 0) GUILayout.Label("Nothing registered yet (most commands appear once you're in a game).");
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }
    }
}
