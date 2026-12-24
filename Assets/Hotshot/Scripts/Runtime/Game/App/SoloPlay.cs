using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Hotshot.App
{
    /// <summary>
    /// Editor-only playtest switch (Tools > Hotshot > Solo Play). When on, pressing Play skips the main
    /// menu and starts a host that only this machine can reach. Always off in builds.
    /// </summary>
    /// <remarks>
    /// Stored per project folder, so Multiplayer Play Mode's virtual players (which run from their own copy
    /// of the project) keep their own setting, off by default, and still get the menu.
    /// </remarks>
    public static class SoloPlay
    {
#if UNITY_EDITOR
        private const string MenuPath = "Tools/Hotshot/Solo Play";

        private static string Key => "Hotshot.SoloPlay." + Application.dataPath;

        public static bool Enabled
        {
            get => EditorPrefs.GetBool(Key, false);
            private set => EditorPrefs.SetBool(Key, value);
        }

        [MenuItem(MenuPath, false, 0)]
        private static void Toggle() => Enabled = !Enabled;

        [MenuItem(MenuPath, true)]
        private static bool ToggleValidate()
        {
            Menu.SetChecked(MenuPath, Enabled);
            return true;
        }
#else
        public static bool Enabled => false;
#endif
    }
}
