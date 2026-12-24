using System;
using UnityEngine;

namespace Hotshot.UI
{
    /// <summary>
    /// The UI's colours, in one place. Every coloured element carries a UiThemeColour that takes its colour from here by
    /// role; the HUD also uses them for what it changes while playing (the hurt flash, low health, downed, teammates).
    /// Edits show at once in Play mode and in Prefab Mode (AppRoot.prefab).
    /// </summary>
    [CreateAssetMenu(menuName = "Hotshot/UI Theme", fileName = "UI Theme")]
    public sealed class UiTheme : ScriptableObject
    {
        [Tooltip("Text and lines: the main colour (numbers, prompts, the crosshair, menu items under the mouse).")]
        public Color text = new(1f, 0.80f, 0.42f, 1f);
        [Tooltip("Quieter text: labels, names, menu items not under the mouse, a dead teammate.")]
        public Color textDim = new(1f, 0.80f, 0.42f, 0.55f);
        [Tooltip("Hurt, low health, downed, bleeding out.")]
        public Color danger = new(1f, 0.32f, 0.24f, 1f);
        [Tooltip("Behind HUD panels and the address box: dark and see-through.")]
        public Color box = new(0f, 0f, 0f, 0.45f);
        [Tooltip("Behind the main menu and the connecting screen.")]
        public Color menuBackground = new(0.03f, 0.03f, 0.04f, 0.92f);
        [Tooltip("Over the game while paused.")]
        public Color pauseBackground = new(0f, 0f, 0f, 0.6f);

        /// <summary>The theme was edited (Inspector): every UiThemeColour using it applies it again.</summary>
        public event Action Changed;

        private void OnValidate() => Changed?.Invoke();
    }
}
