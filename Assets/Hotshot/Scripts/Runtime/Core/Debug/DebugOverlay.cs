using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Hotshot.Core
{
    /// <summary>
    /// The debug overlay: every debug subject (DebugSubjects) on one screen.
    ///  - F3 cycles Off → Tags → Tags + panel (remembered between sessions).
    ///  - Tags: a line over each subject in range, in its state's colour; its world lines too. Chips along the top turn
    ///    whole kinds on and off (remembered).
    ///  - Panel: the subject you're looking at (the one nearest the middle of the screen), in full on the right.
    ///    P pins it (or unpins it): pinned ones stay as small cards under the panel, up to three.
    ///  - Clicking (chips, a tag to pin it, buttons on a sheet) needs a free cursor: open the debug menu (`).
    /// Starts itself in the editor and debug builds.
    /// </summary>
    public sealed class DebugOverlay : MonoBehaviour
    {
        private enum Level { Off, Tags, Panel }

        private const Key LevelKey = Key.F3;
        private const Key PinKey = Key.P;
        private const int MostPinned = 3;
        private const float Range = 80f;         // m: tags and focus only this close
        private const float FocusCone = 0.25f;   // share of the screen's height from its middle that still counts as looking
        private const float PanelWidth = 330f;
        private const string LevelPref = "Hotshot.DebugOverlay.Level";
        private const string HiddenPref = "Hotshot.DebugOverlay.Hidden";

#if UNITY_EDITOR || DEBUG
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            var go = new GameObject("[Debug] Overlay");
            DontDestroyOnLoad(go);
            go.AddComponent<DebugOverlay>();
        }
#endif

        private Level _level;
        private readonly HashSet<string> _hidden = new();
        private readonly List<IDebugSubject> _pinned = new();
        private readonly List<IDebugSubject> _shown = new();      // this frame: in range, kind not hidden
        private readonly SortedDictionary<string, int> _kinds = new();
        private readonly Dictionary<IDebugSubject, DebugTag> _tags = new();
        private readonly DebugSheet _sheet = new();
        private readonly DebugLines _lines = new();
        private IDebugSubject _focused;

        private void Awake()
        {
            _level = (Level)Mathf.Clamp(PlayerPrefs.GetInt(LevelPref, 0), 0, 2);
            foreach (string kind in PlayerPrefs.GetString(HiddenPref, "").Split('|'))
                if (kind.Length > 0) _hidden.Add(kind);
        }

        private static bool IsHost
        {
            get
            {
                NetworkManager net = NetworkManager.Singleton;
                return net != null && net.IsListening && net.IsServer;
            }
        }

        private static bool CursorFree => Cursor.lockState != CursorLockMode.Locked;

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return;
            if (kb[LevelKey].wasPressedThisFrame)
            {
                _level = (Level)(((int)_level + 1) % 3);
                PlayerPrefs.SetInt(LevelPref, (int)_level);
            }
            if (_level == Level.Panel && kb[PinKey].wasPressedThisFrame && _focused != null) TogglePin(_focused);
        }

        private void TogglePin(IDebugSubject subject)
        {
            if (_pinned.Remove(subject)) return;
            if (_pinned.Count >= MostPinned) _pinned.RemoveAt(0);   // the oldest makes room
            _pinned.Add(subject);
        }

        private void ToggleKind(string kind)
        {
            if (!_hidden.Remove(kind)) _hidden.Add(kind);
            PlayerPrefs.SetString(HiddenPref, string.Join("|", _hidden));
        }

        // ============================================================
        // DRAWING
        // ============================================================

        private void OnGUI()
        {
            if (_level == Level.Off) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            DebugStyle.Ensure();

            Gather(cam);
            _lines.Camera = cam;
            foreach (IDebugSubject subject in _shown) subject.DebugLines(_lines);
            foreach (IDebugSubject subject in _shown) DrawTag(cam, subject);
            DrawTopBar();
            if (_level == Level.Panel) DrawPanels();
            DrawHint();
        }

        /// <summary>This frame's subjects: counted per kind, then the ones in range of a kind that's shown, and the focus.</summary>
        private void Gather(Camera cam)
        {
            _kinds.Clear();
            _shown.Clear();
            _pinned.RemoveAll(s => !s.DebugAlive);
            Vector3 eye = cam.transform.position;
            Vector2 middle = new(Screen.width * 0.5f, Screen.height * 0.5f);
            float bestOff = FocusCone * Screen.height;
            IDebugSubject focused = null;

            foreach (IDebugSubject subject in DebugSubjects.Live)
            {
                string kind = subject.DebugKind;
                _kinds[kind] = _kinds.TryGetValue(kind, out int n) ? n + 1 : 1;
                if (_hidden.Contains(kind)) continue;
                Vector3 anchor = subject.DebugAnchor;
                if ((anchor - eye).sqrMagnitude > Range * Range) continue;
                _shown.Add(subject);

                if (!DebugStyle.OnScreen(cam, anchor, out Vector2 at)) continue;
                float off = Vector2.Distance(at, middle);
                if (off >= bestOff) continue;
                bestOff = off;
                focused = subject;
            }
            _focused = focused;
            if (_tags.Count > 256) _tags.Clear();   // tags of subjects long gone
        }

        private DebugTag TagOf(IDebugSubject subject)
        {
            if (!_tags.TryGetValue(subject, out DebugTag tag)) _tags[subject] = tag = new DebugTag();
            tag.Set("", DebugStyle.Neutral);
            subject.DebugTag(tag);
            return tag;
        }

        private void DrawTag(Camera cam, IDebugSubject subject)
        {
            if (!DebugStyle.OnScreen(cam, subject.DebugAnchor, out Vector2 at)) return;
            DebugTag tag = TagOf(subject);
            if (tag.Text.Length == 0) return;

            Vector2 size = DebugStyle.Tag.CalcSize(new GUIContent(tag.Text));
            var rect = new Rect(at.x - (size.x + 26f) * 0.5f, at.y - size.y - 8f, size.x + 26f, size.y + 8f);
            DebugStyle.Fill(rect, DebugStyle.TagBack);
            bool focused = _level == Level.Panel && subject == _focused;
            bool pinned = _pinned.Contains(subject);
            DebugStyle.Outline(rect, focused ? DebugStyle.Text : pinned ? tag.Colour : DebugStyle.Edge, focused ? 2f : 1f);
            DebugStyle.Dot(new Vector2(rect.x + 10f, rect.center.y), tag.Colour);

            Color old = GUI.color;
            GUI.color = tag.Colour;
            GUI.Label(new Rect(rect.x + 18f, rect.y, size.x + 4f, rect.height), tag.Text, DebugStyle.Tag);
            GUI.color = old;

            // Free cursor: clicking a tag pins it.
            if (CursorFree && Event.current.type == EventType.MouseDown && rect.Contains(Event.current.mousePosition))
            {
                TogglePin(subject);
                if (_level == Level.Tags) _level = Level.Panel;
                Event.current.Use();
            }
        }

        private void DrawTopBar()
        {
            GUILayout.BeginArea(new Rect(10f, 10f, Screen.width - 20f, 40f));
            GUILayout.BeginHorizontal();
            GUILayout.Label($"F3  {(_level == Level.Tags ? "Tags" : "Tags + panel")}", DebugStyle.Chip, GUILayout.ExpandWidth(false));
            GUILayout.Space(8f);

            bool wasEnabled = GUI.enabled;
            GUI.enabled = CursorFree;
            foreach (KeyValuePair<string, int> kind in _kinds)
            {
                bool hidden = _hidden.Contains(kind.Key);
                Color old = GUI.color;
                if (hidden) GUI.color = new Color(1f, 1f, 1f, 0.45f);
                if (GUILayout.Button($"{kind.Key} {kind.Value}", DebugStyle.Chip, GUILayout.ExpandWidth(false))) ToggleKind(kind.Key);
                GUI.color = old;
            }
            GUI.enabled = wasEnabled;

            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void DrawPanels()
        {
            GUILayout.BeginArea(new Rect(Screen.width - PanelWidth - 10f, 54f, PanelWidth, Screen.height - 64f));

            if (_focused != null) DrawSheet(_focused);
            else
            {
                GUILayout.BeginVertical(DebugStyle.Card);
                GUILayout.Label("Look at something to see it here.", DebugStyle.Small);
                GUILayout.EndVertical();
            }

            foreach (IDebugSubject subject in new List<IDebugSubject>(_pinned))
            {
                if (subject == _focused) continue;
                GUILayout.Space(8f);
                DrawCard(subject);
            }
            GUILayout.EndArea();
        }

        private void DrawSheet(IDebugSubject subject)
        {
            DebugTag tag = TagOf(subject);
            GUILayout.BeginVertical(DebugStyle.Panel);
            TitleRow(subject, tag, _pinned.Contains(subject) ? "Pinned (P)" : "Pin (P)");
            _sheet.IsHost = IsHost;
            _sheet.Interactive = CursorFree;
            _sheet.Begin();
            subject.DebugSheet(_sheet);
            _sheet.End();
            GUILayout.EndVertical();
        }

        /// <summary>A pinned subject, small: its name, its tag, and Unpin.</summary>
        private void DrawCard(IDebugSubject subject)
        {
            DebugTag tag = TagOf(subject);
            GUILayout.BeginVertical(DebugStyle.Card);
            TitleRow(subject, tag, "Unpin");
            Color old = GUI.color;
            GUI.color = tag.Colour;
            GUILayout.Label(tag.Text, DebugStyle.Value);
            GUI.color = old;
            GUILayout.EndVertical();
        }

        private void TitleRow(IDebugSubject subject, DebugTag tag, string pinLabel)
        {
            GUILayout.BeginHorizontal();
            Rect dot = GUILayoutUtility.GetRect(14f, 20f, GUILayout.ExpandWidth(false));
            DebugStyle.Dot(new Vector2(dot.x + 5f, dot.center.y), tag.Colour, 10f);
            GUILayout.Label(subject.DebugName, DebugStyle.Title);
            GUILayout.FlexibleSpace();
            bool wasEnabled = GUI.enabled;
            GUI.enabled = CursorFree;
            if (GUILayout.Button(pinLabel, DebugStyle.Button, GUILayout.ExpandWidth(false))) TogglePin(subject);
            GUI.enabled = wasEnabled;
            GUILayout.EndHorizontal();
        }

        private static void DrawHint()
        {
            const string Hint = "F3 level · P pin · ` menu (frees the cursor to click)";
            Vector2 size = DebugStyle.Key.CalcSize(new GUIContent(Hint));
            var rect = new Rect(10f, Screen.height - size.y - 18f, size.x + 16f, size.y + 8f);
            DebugStyle.Fill(rect, DebugStyle.CardBack);
            GUI.Label(new Rect(rect.x + 8f, rect.y + 4f, size.x, size.y), Hint, DebugStyle.Key);
        }
    }
}
