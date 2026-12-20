using TMPro;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.UI
{
    /// <summary>
    /// The look of every game screen (not the debug overlay): font, colours, sizes and the sprites they use. One place,
    /// so everything matches. Tools > Hotshot > Rebuild UI builds the HUD and menus from it; the HUD also reads its
    /// colours while playing (the hurt flash, low health, downed). After changing it, rebuild.
    /// </summary>
    [CreateAssetMenu(menuName = "Hotshot/UI Theme", fileName = "UI Theme")]
    public sealed class UiTheme : ScriptableObject
    {
        [Header("Type")]
        [Tooltip("Every text on the HUD and menus. The rebuild makes it from the font in Assets/Hotshot/UI/Fonts if empty.")]
        public TMP_FontAsset font;

        [Header("Colours")]
        [Tooltip("Text and lines: the HUD's main colour.")]
        public Color text = new(1f, 0.80f, 0.42f, 1f);
        [Tooltip("Labels and menu items not under the mouse.")]
        public Color textDim = new(1f, 0.80f, 0.42f, 0.55f);
        [Tooltip("Hurt, low health, downed.")]
        public Color danger = new(1f, 0.32f, 0.24f, 1f);
        [Tooltip("Behind HUD panels: dark and see-through.")]
        public Color box = new(0f, 0f, 0f, 0.45f);
        [Tooltip("Behind the main menu and the connecting screen.")]
        public Color menuBackground = new(0.03f, 0.03f, 0.04f, 0.92f);
        [Tooltip("Over the game while paused.")]
        public Color pauseBackground = new(0f, 0f, 0f, 0.6f);

        [Header("Sizes (canvas units, at 1080 tall)")]
        [Tooltip("Space between the HUD and the edges of the screen.")]
        [Unit("px")] public float margin = 48f;
        [Tooltip("Small labels: HEALTH, AMMO, names.")]
        [Unit("pt")] public float labelSize = 22f;
        [Tooltip("Prompts and hints.")]
        [Unit("pt")] public float bodySize = 26f;
        [Tooltip("The big numbers: health, ammo.")]
        [Unit("pt")] public float numberSize = 72f;
        [Tooltip("Menu items.")]
        [Unit("pt")] public float menuSize = 46f;
        [Tooltip("The game's name on the main menu.")]
        [Unit("pt")] public float titleSize = 132f;

        [Header("Sprites (the rebuild makes these in Assets/Hotshot/UI/Sprites)")]
        [Tooltip("Rounded box, sliced: every panel.")]
        public Sprite boxSprite;
        [Tooltip("Plain white: lines and bars.")]
        public Sprite whiteSprite;
        [Tooltip("A ring: the revive progress around the crosshair.")]
        public Sprite ringSprite;
        [Tooltip("A round dot: the end of the prompt's leader line.")]
        public Sprite dotSprite;
        [Tooltip("Clear in the middle, solid at the edges: the hurt flash.")]
        public Sprite vignetteSprite;
    }
}
