using TMPro;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.UI
{
    /// <summary>Animates "CONNECTING", "CONNECTING.", "CONNECTING.." ... on the TMP text beside it. Runs while paused.</summary>
    [RequireComponent(typeof(TMP_Text))]
    public sealed class UiEllipsis : MonoBehaviour
    {
        [Tooltip("The text before the dots.")]
        [SerializeField] private string baseText = "CONNECTING";
        [Tooltip("How long each step shows (s).")]
        [Unit("s")][SerializeField, Min(0.05f)] private float step = 0.4f;

        private TMP_Text _text;
        private int _shown = -1;

        private void Awake() => _text = GetComponent<TMP_Text>();

        private void OnEnable() => _shown = -1;

        private void Update()
        {
            int dots = (int)(Time.unscaledTime / step) % 4;
            if (dots == _shown) return;
            _shown = dots;
            _text.text = baseText + new string('.', dots);
        }
    }
}
