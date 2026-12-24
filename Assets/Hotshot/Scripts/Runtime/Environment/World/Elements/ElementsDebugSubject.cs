using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>A prop's elements in the debug overlay (F3). Characters, claimants and vehicles show theirs on their own sheets.</summary>
    public sealed class ElementsDebugSubject : IDebugSubject
    {
        private readonly Elements _elements;

        public ElementsDebugSubject(Elements elements) => _elements = elements;

        public string DebugKind => "Props";
        public string DebugName => _elements.name.Replace("(Clone)", "");
        public bool DebugAlive => _elements != null && _elements.IsSpawned;
        public Vector3 DebugAnchor => _elements.Center + Vector3.up * 0.6f;

        public void DebugTag(DebugTag tag) =>
            tag.Set(DebugName + (_elements.IsShocked ? "  SHOCKED" : "") + (_elements.IsBurning ? "  BURNING" : "") + (_elements.IsFrozen ? "  FROZEN" : "") + (_elements.IsWet ? "  wet" : ""),
                    _elements.IsShocked || _elements.IsBurning || _elements.IsFrozen ? DebugStyle.Warn : DebugStyle.Text);

        public void DebugSheet(DebugSheet sheet) => _elements.DebugRows(sheet);

        public void DebugLines(DebugLines lines) { }
    }
}
