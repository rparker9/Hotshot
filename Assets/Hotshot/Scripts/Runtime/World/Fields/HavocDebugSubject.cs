using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>A havoc core in the debug overlay (F3): how long it has left and how many bodies it's throwing (host).</summary>
    public sealed class HavocDebugSubject : IDebugSubject
    {
        private readonly HavocCore _core;

        public HavocDebugSubject(HavocCore core) => _core = core;

        public string DebugKind => "Fields";
        public string DebugName => _core.name.Replace("(Clone)", "");
        public bool DebugAlive => _core != null && _core.IsSpawned;
        public Vector3 DebugAnchor => _core.transform.position + Vector3.up;

        public void DebugTag(DebugTag tag) =>
            tag.Set(_core.IsServer ? $"Havoc {_core.Left:0.0}s  throwing {_core.Holding}" : _core.IsEnding ? "Havoc ENDING" : "Havoc",
                    _core.IsEnding ? DebugStyle.Warn : DebugStyle.Text);

        public void DebugSheet(DebugSheet sheet)
        {
            sheet.Status(_core.IsEnding ? "Collapsing" : "Raging", _core.IsEnding ? DebugStyle.Warn : DebugStyle.Ok);
            sheet.Row("Reach", $"{_core.Reach:0.#} m");
            if (!sheet.HostOnly("Bodies")) return;
            sheet.Row("Left", $"{_core.Left:0.0}s");
            sheet.Row("Throwing", $"{_core.Holding} bodies");
        }

        public void DebugLines(DebugLines lines) { }
    }
}
