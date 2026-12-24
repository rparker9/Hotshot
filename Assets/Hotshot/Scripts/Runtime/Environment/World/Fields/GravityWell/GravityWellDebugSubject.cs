using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>A gravity well in the debug overlay (F3): how long it has left and how many bodies it holds (host), its outline.</summary>
    public sealed class GravityWellDebugSubject : IDebugSubject
    {
        private readonly GravityWell _well;

        public GravityWellDebugSubject(GravityWell well) => _well = well;

        public string DebugKind => "Fields";
        public string DebugName => _well.name.Replace("(Clone)", "");
        public bool DebugAlive => _well != null && _well.IsSpawned;
        public Vector3 DebugAnchor => _well.Middle + Vector3.up * (_well.Radius + 0.5f);

        public void DebugTag(DebugTag tag) =>
            tag.Set(_well.IsServer ? $"Gravity Well {_well.Left:0.0}s  {_well.Holding} held" : "Gravity Well", DebugStyle.Text);

        public void DebugSheet(DebugSheet sheet)
        {
            sheet.Status("Pulling", DebugStyle.Ok);
            sheet.Row("Sphere", $"{_well.Radius:0.#} m radius");
            if (!sheet.HostOnly("Bodies")) return;
            sheet.Row("Left", $"{_well.Left:0.0}s");
            sheet.Row("Holding", $"{_well.Holding} bodies");
        }

        public void DebugLines(DebugLines lines)
        {
            const int sides = 24;
            Vector3 middle = _well.Middle;
            float r = _well.Radius;
            for (int ring = 0; ring < 3; ring++)   // three circles, one around each axis
            {
                Vector3 Point(float turn) => middle + ring switch
                {
                    0 => new Vector3(Mathf.Cos(turn), 0f, Mathf.Sin(turn)),
                    1 => new Vector3(Mathf.Cos(turn), Mathf.Sin(turn), 0f),
                    _ => new Vector3(0f, Mathf.Cos(turn), Mathf.Sin(turn)),
                } * r;
                Vector3 before = Point(0f);
                for (int i = 1; i <= sides; i++)
                {
                    Vector3 next = Point(i * 2f * Mathf.PI / sides);
                    lines.Line(before, next, DebugStyle.Text);
                    before = next;
                }
            }
        }
    }
}
