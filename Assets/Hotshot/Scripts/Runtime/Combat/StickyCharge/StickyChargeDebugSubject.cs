using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>A sticky charge in the debug overlay (F3): its fuse, how far it's been fed, and what it's on.</summary>
    public sealed class StickyChargeDebugSubject : IDebugSubject
    {
        private readonly StickyCharge _charge;

        public StickyChargeDebugSubject(StickyCharge charge) => _charge = charge;

        public string DebugKind => "Charges";
        public string DebugName => _charge.name.Replace("(Clone)", "");
        public bool DebugAlive => _charge != null && _charge.IsSpawned;
        public Vector3 DebugAnchor => _charge.transform.position + Vector3.up * 0.3f;

        public void DebugTag(DebugTag tag) =>
            tag.Set($"{_charge.Left:0.0}s ×{_charge.Pressure:0.0}", _charge.Pressure > 1f ? DebugStyle.Warn : DebugStyle.Text);

        public void DebugSheet(DebugSheet sheet)
        {
            sheet.Status(_charge.Pressure > 1f ? "Fed" : "Burning", _charge.Pressure > 1f ? DebugStyle.Warn : DebugStyle.Ok);
            sheet.Row("Left", $"{_charge.Left:0.00}s");
            sheet.Row("Pressure", $"×{_charge.Pressure:0.0}, reaching {_charge.Reach:0.0} m");
            sheet.Row("Stuck to", _charge.On);
        }

        public void DebugLines(DebugLines lines) { }
    }
}
