using System;
using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Core
{
    /// <summary>
    /// Whether the local game is paused. The one owner of pause state: UI shows the pause menu from
    /// Changed, input stops reading gameplay actions while IsPaused.
    /// Only freezes time offline; while networking runs the world keeps going for everyone else.
    /// Also owns the game speed (the console's timescale), which pausing offline sets aside and unpausing restores.
    /// </summary>
    public static class GamePause
    {
        public static bool IsPaused { get; private set; }

        /// <summary>Raised with the new value whenever IsPaused changes.</summary>
        public static event Action<bool> Changed;

        /// <summary>Game speed while not paused: 1 is normal (the console's timescale sets it).</summary>
        public static float Speed { get; private set; } = 1f;

        public static void Set(bool paused)
        {
            if (paused == IsPaused) return;
            IsPaused = paused;
            ApplyTimeScale();
            Changed?.Invoke(paused);
        }

        /// <summary>Set the game speed (0 stops time). Only on this machine: ConsoleNet sends it to the others.</summary>
        public static void SetSpeed(float speed)
        {
            Speed = Mathf.Max(0f, speed);
            ApplyTimeScale();
        }

        private static void ApplyTimeScale()
        {
            var nm = NetworkManager.Singleton;
            bool netRunning = nm != null && nm.IsListening;
            Time.timeScale = IsPaused && !netRunning ? 0f : Speed;
        }

        public static void Toggle() => Set(!IsPaused);

        // Statics survive Play Mode when domain reload is off; start each session clean.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            IsPaused = false;
            Speed = 1f;
            Changed = null;
        }
    }
}
