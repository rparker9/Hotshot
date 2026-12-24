using UnityEngine;
using Hotshot.Core;

namespace Hotshot.UI
{
    /// <summary>
    /// Switches the game's screens: main menu, HUD, pause menu, connecting overlay. While paused the HUD is hidden but
    /// keeps running (only its Canvas is switched off), so its timers and the downed grey carry on underneath.
    /// </summary>
    public sealed class UIRoot : MonoBehaviour
    {
        [Header("Scene UI (assign in inspector)")]
        [SerializeField] private GameObject _mainMenuCanvas;
        [SerializeField] private GameObject _hudCanvas;
        [SerializeField] private GameObject _pauseCanvas;
        [SerializeField] private GameObject _connectingOverlay;

        private void Awake()
        {
            // Fail fast (editor-time wiring is now required).
            if (_pauseCanvas == null)
                Debug.LogWarning("UIRoot: PauseCanvas is not assigned.");
            if (_hudCanvas == null)
                Debug.LogWarning("UIRoot: HudCanvas is not assigned.");
            if (_mainMenuCanvas == null)
                Debug.LogWarning("UIRoot: MainMenuCanvas is not assigned.");
            if (_connectingOverlay == null)
                Debug.LogWarning("UIRoot: ConnectingOverlay is not assigned.");

            GamePause.Changed += OnPauseChanged;
        }

        private void OnDestroy() => GamePause.Changed -= OnPauseChanged;

        private void OnPauseChanged(bool paused)
        {
            Set(_pauseCanvas, paused);
            ShowHud(!paused);
        }

        public void ShowMainMenu()
        {
            Set(_mainMenuCanvas, true);
            Set(_hudCanvas, false);
            ShowHud(true);   // ready for next time
            Set(_pauseCanvas, false);
            // Connecting overlay controlled separately.
        }

        public void ShowInGame()
        {
            Set(_mainMenuCanvas, false);
            Set(_hudCanvas, true);
            ShowHud(!GamePause.IsPaused);
            Set(_pauseCanvas, GamePause.IsPaused);
        }

        public void ShowConnecting(bool show)
        {
            Set(_connectingOverlay, show);
        }

        /// <summary>The HUD drawn or not, without switching it off (it keeps updating).</summary>
        private void ShowHud(bool visible)
        {
            if (_hudCanvas != null && _hudCanvas.TryGetComponent(out Canvas canvas)) canvas.enabled = visible;
        }

        private static void Set(GameObject go, bool active)
        {
            if (go != null) go.SetActive(active);
        }
    }
}
