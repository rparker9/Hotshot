using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// A steady stream of lightning between two bodies, on every machine: made by the first jump from one to the other
    /// (Elements.Looks), kept on by each one after it, and gone soon after they stop. Nothing is sent for it: the jumps are.
    /// </summary>
    [DefaultExecutionOrder(110)]   // LateUpdate: after the bodies have moved
    public sealed class ArcLink : MonoBehaviour
    {
        // How long it stays on after a jump (s): a bit longer than the last two were apart, since a gun spinning up strikes
        // slowly at first. The first one can't know, so it gets the most.
        private const float HoldLeast = 0.25f, HoldMost = 0.55f, HoldSlack = 0.15f;
        // It grows as the hits speed up (a gun spinning up): full when they're this close together (s), less in proportion.
        private const float FullGap = 0.13f, LeastPower = 0.35f, Grow = 1.5f;   // Grow: a second, at most
        private const float DimLeast = 0.45f;   // how bright the thinnest would be
        private const float FadeIn = 0.04f, FadeOut = 0.12f;   // s
        private const float Bow = 0.12f;   // it arches upward by this share of its length

        private static readonly Dictionary<(Elements, Elements), ArcLink> s_links = new();

        private (Elements From, Elements To) _ends;
        private ArcStream _stream;
        private float _power = LeastPower, _powerNow = LeastPower, _renewed, _until, _level, _width, _writhe;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => s_links.Clear();

        /// <summary>Lightning just jumped from one to the other: start their stream, or keep it on.</summary>
        public static void Renew(ArcBolt looks, Elements from, Elements to, float width, float writhe)
        {
            if (looks == null) return;   // ElementSettings' OnValidate says so
            float hold = HoldMost;
            if (!s_links.TryGetValue((from, to), out ArcLink link) || link == null)
            {
                link = new GameObject("Arc Link").AddComponent<ArcLink>();
                link._ends = (from, to);
                link._stream = ArcStream.Make(looks, "Stream", link.transform);
                s_links[(from, to)] = link;
            }
            else
            {
                float gap = Time.time - link._renewed;
                if (gap <= 0f) return;   // twice in one frame (late packets together): says nothing about the pace
                hold = Mathf.Clamp(gap * 1.2f + HoldSlack, HoldLeast, HoldMost);
                link._power = Mathf.Clamp(FullGap / gap, LeastPower, 1f);
            }
            link._renewed = Time.time;
            link._width = width;
            link._writhe = writhe;
            link._until = Time.time + hold;
        }

        private void LateUpdate()
        {
            bool on = Time.time < _until;
            _level = Mathf.MoveTowards(_level, on ? 1f : 0f, Time.deltaTime / (on ? FadeIn : FadeOut));
            if (_ends.From == null || _ends.To == null || _stream == null || (!on && _level <= 0f))
            {
                Destroy(gameObject);
                return;
            }
            _powerNow = Mathf.MoveTowards(_powerNow, _power, Grow * Time.deltaTime);
            Vector3 from = _ends.From.Surface(_ends.To.Center);
            Vector3 to = _ends.To.Surface(from);
            Vector3 along = to - from;
            _stream.Draw(from, along * 0.5f + Vector3.up * (along.magnitude * Bow), to, _width * _powerNow, _writhe * _powerNow,
                         _level * Mathf.Lerp(DimLeast, 1f, _powerNow), lands: true);
        }

        private void OnDestroy()
        {
            if (s_links.TryGetValue(_ends, out ArcLink link) && ReferenceEquals(link, this)) s_links.Remove(_ends);
        }
    }
}
