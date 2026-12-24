using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>A Longinus spear in the debug overlay (F3): what it's in, and on the host how many it holds and for how long.</summary>
    public sealed class LonginusDebugSubject : IDebugSubject
    {
        private readonly LonginusSpear _spear;

        public LonginusDebugSubject(LonginusSpear spear) => _spear = spear;

        public string DebugKind => "Spears";
        public string DebugName => _spear.name.Replace("(Clone)", "");
        public bool DebugAlive => _spear != null && _spear.IsSpawned;
        public Vector3 DebugAnchor => _spear.transform.position + Vector3.up * 0.3f;

        public void DebugTag(DebugTag tag) =>
            tag.Set(_spear.IsCarrying ? "carrying" : _spear.IsServer ? $"{_spear.Left:0.0}s" : "stuck", _spear.IsCarrying ? DebugStyle.Warn : DebugStyle.Text);

        public void DebugSheet(DebugSheet sheet)
        {
            sheet.Status(_spear.IsCarrying ? "Carrying" : "Stuck", _spear.IsCarrying ? DebugStyle.Warn : DebugStyle.Ok);
            sheet.Row("In", _spear.In);
            if (!_spear.IsServer) return;
            sheet.Row("Holds", $"{_spear.Holding}");
            if (!_spear.IsCarrying) sheet.Row("Left", $"{_spear.Left:0.0}s");
            if (_spear.Shake > 0f) sheet.Row("Shake", $"{_spear.Shake:0.0} m/s²");
        }

        public void DebugLines(DebugLines lines) { }
    }
}
