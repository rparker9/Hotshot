using UnityEngine;

namespace Hotshot.UI
{
    /// <summary>
    /// The colours the HUD changes while playing: the hurt flash, low health, downed, the teammate list. The rest of the
    /// UI's look (fonts, sizes, sprites, fixed colours) is set on the objects in AppRoot.prefab; keep those matching.
    /// </summary>
    [CreateAssetMenu(menuName = "Hotshot/UI Theme", fileName = "UI Theme")]
    public sealed class UiTheme : ScriptableObject
    {
        [Tooltip("Text and lines: the HUD's main colour (health, ammo, revive progress).")]
        public Color text = new(1f, 0.80f, 0.42f, 1f);
        [Tooltip("Quieter text: a dead teammate.")]
        public Color textDim = new(1f, 0.80f, 0.42f, 0.55f);
        [Tooltip("Hurt, low health, downed, bleeding out.")]
        public Color danger = new(1f, 0.32f, 0.24f, 1f);
        [Tooltip("Behind HUD panels when nothing's wrong: the health box goes back to this after a hurt flash.")]
        public Color box = new(0f, 0f, 0f, 0.45f);
    }
}
