using UnityEngine;
using UnityEngine.UI;

namespace Hotshot.UI
{
    /// <summary>
    /// Gives the Graphic beside it (an Image or a text) its colour from the UI Theme, by role, so changing the theme
    /// recolours the whole UI. A menu item (a Button on its text) gets the theme's dim colour, brightening under the mouse.
    ///
    /// Applied in Play mode (and again whenever the theme is edited while playing), and in the Editor only in Prefab Mode
    /// (open AppRoot.prefab): never on the AppRoot copies in scenes, where it would turn into scene overrides.
    /// On what the HUD colours itself while playing (the health number and box, the downed title and bar, teammate values)
    /// it's only for the Prefab Mode preview: the HUD sets those every frame, so it wins.
    /// </summary>
    [ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(Graphic))]
    public sealed class UiThemeColour : MonoBehaviour
    {
        public enum Role { Text, Dim, Danger, Box, MenuBackground, PauseBackground, MenuItem }

        [Tooltip("Where the colours come from (Data/UI/UI Theme).")]
        [SerializeField] private UiTheme theme;
        [Tooltip("Which of the theme's colours. Menu Item: a Button on this text, dim until the mouse is on it.")]
        [SerializeField] private Role role;
        [Tooltip("Multiplies the colour's alpha: lower = more see-through (the crosshair is 0.9, the leader line 0.75).")]
        [SerializeField, Range(0f, 1f)] private float alpha = 1f;

        private UiTheme _listeningTo;

        private void OnEnable()
        {
            Listen();
            Apply();
        }

        private void OnDisable() => Listen(stop: true);

        private void OnValidate()
        {
            if (!isActiveAndEnabled) return;
            Listen();
            Apply();
        }

        private void Listen(bool stop = false)
        {
            if (_listeningTo != null) _listeningTo.Changed -= Apply;
            _listeningTo = stop ? null : theme;
            if (_listeningTo != null) _listeningTo.Changed += Apply;
        }

        /// <summary>The theme's colour for this role onto the Graphic (and a menu item's Button).</summary>
        public void Apply()
        {
            if (this == null || !ShouldApply()) return;
            if (theme == null)
            {
                if (Application.isPlaying)
                    Debug.LogError($"[UiThemeColour] {name}: no UI Theme assigned, so it keeps its own colour. Assign Data/UI/UI Theme.", this);
                return;
            }
            var graphic = GetComponent<Graphic>();

            if (role == Role.MenuItem)
            {
                graphic.color = Color.white;   // the Button's tint is the colour
                if (TryGetComponent(out Selectable selectable))
                {
                    ColorBlock colours = selectable.colors;
                    colours.normalColor = theme.textDim;
                    colours.highlightedColor = theme.text;
                    colours.selectedColor = theme.text;
                    colours.pressedColor = Color.white;
                    colours.disabledColor = new Color(theme.textDim.r, theme.textDim.g, theme.textDim.b, theme.textDim.a * 0.4f);
                    selectable.colors = colours;
                }
                else if (Application.isPlaying)
                {
                    Debug.LogWarning($"[UiThemeColour] {name}: Menu Item but no Button on it; use Text or add the Button.", this);
                }
                return;
            }

            Color colour = role switch
            {
                Role.Dim => theme.textDim,
                Role.Danger => theme.danger,
                Role.Box => theme.box,
                Role.MenuBackground => theme.menuBackground,
                Role.PauseBackground => theme.pauseBackground,
                _ => theme.text,
            };
            colour.a *= alpha;
            graphic.color = colour;
        }

        /// <summary>Playing, or editing the prefab itself; not a prefab's copy in a scene (that would be a scene override).</summary>
        private bool ShouldApply()
        {
            if (Application.isPlaying) return true;
#if UNITY_EDITOR
            return UnityEditor.SceneManagement.PrefabStageUtility.GetPrefabStage(gameObject) != null;
#else
            return false;
#endif
        }
    }
}
