using UnityEngine;
using UnityEngine.InputSystem;

namespace Hotshot.Characters
{
    /// <summary>
    /// On-screen debug readout for every character on this machine, top right. Toggle with F3 (alongside the vehicle
    /// readout). For now: each character's ragdoll (CharacterRagdoll.DebugSummary). Put one anywhere in the scene.
    /// </summary>
    public sealed class CharacterDebugOverlay : MonoBehaviour
    {
        [SerializeField] private Key toggleKey = Key.F3;
        [SerializeField] private bool visibleOnStart = false;
        [Tooltip("UI scale (1 = 1080p-ish)")]
        [SerializeField] private float scale = 1f;
        [SerializeField] private float width = 420f;

        private bool _visible;
        private CharacterRagdoll[] _ragdolls = new CharacterRagdoll[0];
        private float _nextRefresh;
        private GUIStyle _box, _label, _header;

        private void Start() => _visible = visibleOnStart;

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb[toggleKey].wasPressedThisFrame) _visible = !_visible;

            // Characters come and go; looking them up twice a second is plenty.
            if (_visible && Time.unscaledTime >= _nextRefresh)
            {
                _nextRefresh = Time.unscaledTime + 0.5f;
                _ragdolls = FindObjectsByType<CharacterRagdoll>();
            }
        }

        private void OnGUI()
        {
            if (!_visible) return;
            EnsureStyles();

            Matrix4x4 old = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float screenWidth = Screen.width / Mathf.Max(0.01f, scale);

            GUILayout.BeginArea(new Rect(screenWidth - width - 10f, 10f, width, 600f));
            GUILayout.BeginVertical(_box);
            GUILayout.Label("PLAYERS  (F3)", _header);

            int shown = 0;
            foreach (CharacterRagdoll ragdoll in _ragdolls)
            {
                if (ragdoll == null || !ragdoll.IsSpawned) continue;
                shown++;
                CharacterRoot character = ragdoll.GetComponent<CharacterRoot>();
                string who = character == null ? "?"
                           : character.IsLocal ? "you"
                           : !character.IsPlayerControlled ? "NPC"
                           : $"client {ragdoll.OwnerClientId}";
                GUILayout.Space(4);
                GUILayout.Label($"<b>{ragdoll.name}</b>  ({who})", _label);
                GUILayout.Label("Ragdoll  " + ragdoll.DebugSummary(), _label);
            }
            if (shown == 0) GUILayout.Label("no spawned characters with a CharacterRagdoll", _label);

            GUILayout.EndVertical();
            GUILayout.EndArea();
            GUI.matrix = old;
        }

        private void EnsureStyles()
        {
            if (_box != null) return;

            var bg = new Texture2D(1, 1);
            bg.SetPixel(0, 0, new Color(0f, 0f, 0f, 0.75f));
            bg.Apply();

            _box = new GUIStyle(GUI.skin.box) { padding = new RectOffset(10, 10, 8, 8) };
            _box.normal.background = bg;

            _label = new GUIStyle(GUI.skin.label) { richText = true, fontSize = 13, margin = new RectOffset(0, 0, 0, 0) };
            _label.normal.textColor = Color.white;

            _header = new GUIStyle(_label) { fontStyle = FontStyle.Bold };
            _header.normal.textColor = new Color(1f, 0.85f, 0.4f);
        }
    }
}
