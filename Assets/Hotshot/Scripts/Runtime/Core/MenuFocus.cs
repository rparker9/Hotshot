using System;
using UnityEngine;

namespace Hotshot.Core
{
    /// <summary>
    /// Whether a menu that needs the mouse is open (e.g. the debug console). While it is, gameplay input stops and the
    /// cursor is free, but unlike GamePause the game carries on. Esc closes it instead of pausing.
    /// </summary>
    public static class MenuFocus
    {
        public static bool IsOpen { get; private set; }

        /// <summary>Raised with the new value whenever IsOpen changes.</summary>
        public static event Action<bool> Changed;

        public static void Set(bool open)
        {
            if (open == IsOpen) return;
            IsOpen = open;
            Changed?.Invoke(open);
        }

        // Statics survive Play Mode when domain reload is off; start each session clean.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            IsOpen = false;
            Changed = null;
        }
    }
}
