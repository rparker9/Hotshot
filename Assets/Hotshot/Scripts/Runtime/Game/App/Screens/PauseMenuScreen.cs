using UnityEngine;
using Hotshot.Core;

namespace Hotshot.App
{
    public sealed class PauseMenuScreen : MonoBehaviour
    {
        private AppFlow _flow;

        private void Start()
        {
            _flow = AppRoot.Instance.Flow;
        }

        public void OnResumePressed() => GamePause.Set(false);

        public void OnDisconnectPressed()
        {
            // Unpause locally before leaving (same pathway)
            OnResumePressed();
            _flow.DisconnectToMenu();
        }

        public void OnQuitPressed()
        {
            // Unpause locally before quitting (same pathway)
            OnResumePressed();

    #if UNITY_EDITOR
            // Application.Quit() does not work in the editor so stop playing instead
            UnityEditor.EditorApplication.isPlaying = false;
    #else
            Application.Quit();
    #endif
        }
    }
}
