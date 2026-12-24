using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Hotshot.UI
{
    /// <summary>One line of the HUD's teammate list: a name and their health, or DOWNED / DEAD. HudController fills it.</summary>
    public sealed class HudTeammateRow : MonoBehaviour
    {
        [Tooltip("Their name.")]
        public TMP_Text nameText;
        [Tooltip("Their health out of 100, or what's wrong.")]
        public TMP_Text valueText;
        [Tooltip("The panel behind it (flashes when they go down).")]
        public Image box;

        // What's shown, so the text is only rebuilt when it changes.
        [System.NonSerialized] public string ShownName;
        [System.NonSerialized] public int ShownValue = int.MinValue;
    }
}
