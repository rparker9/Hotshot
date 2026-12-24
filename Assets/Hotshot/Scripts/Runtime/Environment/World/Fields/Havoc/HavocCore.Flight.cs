using System.Collections.Generic;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// The core as the gun fires it: straight ahead at one speed, through bodies, until a wall or the end of its range. It lashes
    /// what it passes, and doesn't let go: everything it threw keeps tumbling for a while in its wake (Elements.Havoc.cs), then
    /// drops. As it ends it lashes everything near it once more.
    /// Every machine flies its own copy of the look along the same line, from when it hears of it, so it's smooth and each lash
    /// (which comes just as late) lines up with it. The server's is the one that counts.
    /// </summary>
    public sealed partial class HavocCore
    {
        private const float FirstLash = 0.08f;     // s: it's past things quickly
        private const float FromMuzzle = 0.3f;     // s to slide from the muzzle onto the line from the eye
        private const float GrowTime = 0.2f, StartSize = 0.35f;   // it leaves the gun small
        private const float Slim = 0.05f;          // m: its heart, which stops at a wall it was too close to for all of it

        [Header("Flying (x: from a tap, y: at full charge)")]
        [Tooltip("How fast it flies. Lower = longer beside everything it passes.")]
        [Unit("m/s")][SerializeField, Min(0.1f)] private float flySpeed = 15f;
        [Tooltip("How far it flies if no wall stops it.")]
        [Unit("m")][SerializeField] private Vector2 flyDistance = new(12f, 30f);
        [Tooltip("How far to each side it lashes as it flies. Walls block it.")]
        [Unit("m")][SerializeField] private Vector2 flyReach = new(2.5f, 5f);
        [Tooltip("How long things keep tumbling once it has passed. Higher = more chaos behind it.")]
        [Unit("s")][SerializeField] private Vector2 wake = new(0.75f, 1.5f);

        private readonly HashSet<Elements> _thrown = new();   // server: everything it has lashed: Most Bodies in all, not at once
        private Vector3 _start, _shownAt;
        private float _flown, _age;
        private bool _arrived;

        /// <summary>Every machine: fired from a gun, not thrashing about on the spot.</summary>
        public bool Flies => _way.Value != Vector3.zero;
        /// <summary>Every machine: how far it has flown (m).</summary>
        public float Flown => _flown;

        /// <summary>SERVER, before it spawns: fly this way (length 1) from where it is.</summary>
        /// <param name="muzzle">Where it seems to come from.</param>
        public void ServerFly(in Elements.Lighter by, float charge, Vector3 way, Vector3 muzzle)
        {
            _by = by;
            _startCharge = Mathf.Clamp01(charge);
            _startWay = way;
            _startMuzzle = muzzle - transform.position;
        }

        private void BeginFlight()
        {
            _start = _shownAt = transform.position;
            _look.Fade = StartSize;
            _look.ShowAt(_shownAt + _muzzle.Value);
        }

        /// <summary>Every machine, every frame.</summary>
        private void Fly(float dt)
        {
            _age += dt;
            if (!_ending.Value) _look.Fade = Mathf.MoveTowards(_look.Fade, 1f, dt * (1f - StartSize) / GrowTime);
            if (!_arrived && !_ending.Value)
            {
                Vector3 way = _way.Value;
                float step = Mathf.Min(flySpeed * dt, Mathf.Lerp(flyDistance.x, flyDistance.y, Charge) - _flown);
                if (FieldSweep.World(_shownAt, _look.Radius, way, step + Skin, out RaycastHit hit) || FieldSweep.World(_shownAt, Slim, way, step + Skin, out hit))
                {
                    step = Mathf.Max(0f, hit.distance - Skin);
                    _arrived = true;
                }
                _shownAt += way * step;
                _flown += step;
                if (_flown >= Mathf.Lerp(flyDistance.x, flyDistance.y, Charge) - 0.001f) _arrived = true;
                if (IsServer) transform.position = _shownAt;
            }
            _look.ShowAt(_shownAt + _muzzle.Value * (1f - Mathf.Clamp01(_age / FromMuzzle)));
        }

        /// <summary>SERVER, every physics step.</summary>
        private void Sweep()
        {
            Catch();
            LashDue(all: _arrived);   // one last time, as it ends
            if (_arrived) Collapse();
        }

        /// <summary>SERVER: it can throw this: something ahead of where it was fired, not whoever fired it, and not one too many.</summary>
        private bool MayThrow(Elements body) =>
            body.transform != _by.Root && Vector3.Dot(body.Center - _start, _way.Value) > 0f &&
            (_thrown.Contains(body) || _thrown.Count < MostBodies);
    }
}
