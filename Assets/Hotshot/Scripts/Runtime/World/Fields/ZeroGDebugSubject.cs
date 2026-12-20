using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>A zero-g field in the debug overlay (F3): how long it has left and how many bodies it holds (host), its outline.</summary>
    public sealed class ZeroGDebugSubject : IDebugSubject
    {
        private readonly ZeroGField _field;

        public ZeroGDebugSubject(ZeroGField field) => _field = field;

        public string DebugKind => "Fields";
        public string DebugName => _field.name.Replace("(Clone)", "");
        public bool DebugAlive => _field != null && _field.IsSpawned;
        public Vector3 DebugAnchor => _field.transform.position + Vector3.up * 2.5f;

        public void DebugTag(DebugTag tag) =>
            tag.Set(_field.IsServer ? $"Zero-G {_field.Left:0.0}s  {_field.Holding} floating" : _field.IsEnding ? "Zero-G ENDING" : "Zero-G",
                    _field.IsEnding ? DebugStyle.Warn : DebugStyle.Text);

        public void DebugSheet(DebugSheet sheet)
        {
            sheet.Status(_field.IsEnding ? "Ending" : "Floating", _field.IsEnding ? DebugStyle.Warn : DebugStyle.Ok);
            sheet.Row("Column", $"{_field.Radius:0.#} m radius, {_field.Height:0.#} m tall");
            if (!sheet.HostOnly("Bodies")) return;
            sheet.Row("Left", $"{_field.Left:0.0}s");
            sheet.Row("Floating", $"{_field.Holding} bodies");
        }

        public void DebugLines(DebugLines lines)
        {
            const int sides = 24;
            Vector3 middle = _field.transform.position;
            Vector3 before = middle + Vector3.right * _field.Radius;
            for (int i = 1; i <= sides; i++)
            {
                float turn = i * 2f * Mathf.PI / sides;
                Vector3 next = middle + new Vector3(Mathf.Cos(turn), 0f, Mathf.Sin(turn)) * _field.Radius;
                lines.Line(before, next, DebugStyle.Text);
                before = next;
            }
        }
    }
}
