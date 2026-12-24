using System;
using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.UI
{
    /// <summary>
    /// Icons for keys and mouse buttons, looked up by Input System control name (what a binding's path ends
    /// with: "e", "space", "leftShift", "leftButton"). Letters, digits and F-keys match a sprite of the same
    /// name, ignoring case (control "e" -> sprite "E"). Keys whose sprite is named differently go in Aliases.
    /// </summary>
    [CreateAssetMenu(menuName = "Hotshot/Key Icon Set")]
    public sealed class KeyIconSet : ScriptableObject
    {
        [Serializable]
        public struct Alias
        {
            [Tooltip("Input System control name, e.g. leftShift")]
            public string control;
            [Tooltip("Sprite name, e.g. shift")]
            public string sprite;

            public Alias(string control, string sprite) { this.control = control; this.sprite = sprite; }
        }

        [Tooltip("Every key icon. Select the sprites in the Project window and drag them onto this list.")]
        [SerializeField] private Sprite[] icons = Array.Empty<Sprite>();

        [Tooltip("Controls whose icon isn't simply named after the key")]
        [SerializeField] private Alias[] aliases =
        {
            new("space", "space_bar"),
            new("leftShift", "shift"), new("rightShift", "shift"),
            new("leftCtrl", "ctrl"), new("rightCtrl", "ctrl"),
            new("leftAlt", "alt"), new("rightAlt", "alt"),
            new("escape", "esc"),
            new("upArrow", "up_arrow"), new("downArrow", "down_arrow"),
            new("leftArrow", "left_arrow"), new("rightArrow", "right_arrow"),
            new("pageUp", "pgup"), new("pageDown", "pgdn"),
            new("delete", "del"), new("insert", "ins"),
            new("leftButton", "left_mouse"), new("rightButton", "right_mouse"), new("middleButton", "middle_mouse"),
        };

        private Dictionary<string, Sprite> _byName;
        private Dictionary<string, string> _aliasOf;

        /// <summary>The icon for a control name, or null if this set has none.</summary>
        public Sprite Find(string control)
        {
            if (string.IsNullOrEmpty(control)) return null;
            if (_byName == null) Build();

            string name = _aliasOf.TryGetValue(control.ToLowerInvariant(), out string alias) ? alias : control;
            return _byName.TryGetValue(name.ToLowerInvariant(), out Sprite sprite) ? sprite : null;
        }

        private void Build()
        {
            _byName = new Dictionary<string, Sprite>();
            foreach (Sprite s in icons)
                if (s != null) _byName[s.name.ToLowerInvariant()] = s;

            _aliasOf = new Dictionary<string, string>();
            foreach (Alias a in aliases)
                if (!string.IsNullOrEmpty(a.control) && !string.IsNullOrEmpty(a.sprite))
                    _aliasOf[a.control.ToLowerInvariant()] = a.sprite;
        }

        // Rebuild after edits in the inspector.
        private void OnValidate() => _byName = null;
    }
}
