using UnityEngine;

namespace Hotshot.Combat
{
    /// <summary>
    /// How fast a gun's barrel is spinning, 0 (still) to 1 (full speed), for guns that speed up as they fire
    /// (FiringSettings.spinUp; the Minigun family). Worked out from the shots alone, so the owner, the server and everyone
    /// else each keep their own and agree, with nothing sent:
    ///   - a shot soon after the last one (its interval plus Hold): it kept turning, and sped up for that long;
    ///   - later than that: it wound down for the rest.
    /// Plain C#, no Unity objects. Call Fired once per shot.
    /// </summary>
    public sealed class BarrelSpin
    {
        private const float Hold = 0.25f;   // s past the interval before it winds down: late packets, the raise to aim

        private float _spin;                                // as of the last shot
        private float _last = float.NegativeInfinity;       // when that was

        /// <summary>The spin now, if nothing is fired. 1 for a gun that doesn't spin up.</summary>
        public float At(FiringSettings firing, float now)
        {
            if (!firing.SpinsUp) return 1f;
            float idle = now - _last - firing.IntervalAt(_spin) - Hold;
            return idle <= 0f ? _spin : Mathf.Max(0f, _spin - idle / firing.windDown);
        }

        /// <summary>What the spin would be if a shot were fired now.</summary>
        public float IfFired(FiringSettings firing, float now)
        {
            if (!firing.SpinsUp) return 1f;
            float gap = now - _last;
            return gap <= firing.IntervalAt(_spin) + Hold ? Mathf.Min(1f, _spin + gap / firing.spinUp) : At(firing, now);
        }

        /// <summary>A shot was fired.</summary>
        public void Fired(FiringSettings firing, float now)
        {
            _spin = firing.SpinsUp ? IfFired(firing, now) : 0f;
            _last = now;
        }

        /// <summary>Stopped dead (put away, switched, knocked down).</summary>
        public void Reset()
        {
            _spin = 0f;
            _last = float.NegativeInfinity;
        }
    }
}
