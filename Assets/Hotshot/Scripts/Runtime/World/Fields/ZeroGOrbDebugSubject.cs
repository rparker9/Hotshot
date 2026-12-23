using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>A zero-g orb in the debug overlay (F3): how long it has left and how many bodies it carries (host).</summary>
    public sealed class ZeroGOrbDebugSubject : IDebugSubject
    {
        private readonly ZeroGOrb _orb;

        public ZeroGOrbDebugSubject(ZeroGOrb orb) => _orb = orb;

        public string DebugKind => "Fields";
        public string DebugName => _orb.name.Replace("(Clone)", "");
        public bool DebugAlive => _orb != null && _orb.IsSpawned;
        public Vector3 DebugAnchor => _orb.transform.position + Vector3.up * _orb.Radius;

        public void DebugTag(DebugTag tag) =>
            tag.Set(_orb.IsServer ? $"Orb {_orb.Left:0.0}s  carrying {_orb.Holding}" : _orb.IsEnding ? "Orb ENDING" : "Orb",
                    _orb.IsEnding ? DebugStyle.Warn : DebugStyle.Text);

        public void DebugSheet(DebugSheet sheet)
        {
            sheet.Status(_orb.IsEnding ? "Ending" : _orb.IsBlocked ? "Hovering at a wall" : "Drifting", _orb.IsEnding ? DebugStyle.Warn : DebugStyle.Ok);
            sheet.Row("Radius", $"{_orb.Radius:0.#} m");
            if (!sheet.HostOnly("Bodies")) return;
            sheet.Row("Left", $"{_orb.Left:0.0}s");
            sheet.Row("Carrying", $"{_orb.Holding} bodies");
        }

        public void DebugLines(DebugLines lines) { }
    }
}
