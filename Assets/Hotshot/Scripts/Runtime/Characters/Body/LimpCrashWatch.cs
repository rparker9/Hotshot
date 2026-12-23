using UnityEngine;

namespace Hotshot.Characters
{
    /// <summary>
    /// SERVER: tells when a limp body hits something solid, from its velocity alone (CharacterRagdoll.Impacts.cs). What counts is
    /// how much of the velocity it had is gone, or turned back: stopped dead from 12 m/s is 12, bouncing off at 8 the other way
    /// is 20, sliding on past is next to nothing. Speeding up never counts.
    /// Pushes (a blast, havoc, a field) and gravity change its velocity too: they're told apart by adding them up
    /// (Pushed), so only what's left over can be a crash. Plain C#.
    /// </summary>
    internal struct LimpCrashWatch
    {
        private const float Quiet = 0.5f;   // m/s in a step: less isn't a crash, only sliding or air

        private Vector3 _before;    // its velocity just before the crash
        private Vector3 _pushed;    // what pushes have changed it by since then
        private Vector3 _coming;    // pushes the physics hasn't run yet...
        private float _comingAt;    // ...until its step at this time (Time.fixedTime)
        private float _since, _dealt;

        /// <summary>Just went limp: this is how fast it's going, and that's no crash.</summary>
        public void Begin(Vector3 velocity, float now)
        {
            _coming = Vector3.zero;
            Restart(velocity, now);
        }

        /// <summary>Something pushed it: this change of velocity (m/s) is no crash.</summary>
        public void Pushed(Vector3 change)
        {
            float at = Time.inFixedTimeStep ? Time.fixedTime : Time.fixedTime + Time.fixedDeltaTime;
            if (at > _comingAt + Time.fixedDeltaTime * 0.5f)   // the ones before have been run by then
            {
                _pushed += _coming;
                _coming = Vector3.zero;
                _comingAt = at;
            }
            _coming += change;
        }

        /// <summary>Every physics step. The damage newly due (0 if none), and the speed lost so far in this crash.</summary>
        /// <param name="window">A crash lasts this long (s) at most: only the worst of it hurts.</param>
        public float Step(Vector3 velocity, float now, float window, float start, float perSpeed, out float lost)
        {
            _pushed += Physics.gravity * Time.fixedDeltaTime;
            if (_comingAt < Time.fixedTime - Time.fixedDeltaTime * 0.5f)
            {
                _pushed += _coming;
                _coming = Vector3.zero;
            }

            // Both have to say so: what really happened to it, and what's left once the pushes are taken out. Pressed against a
            // wall by a field, it isn't going anywhere (the first is nothing); turned by havoc in mid-air, the second is.
            lost = Mathf.Min(Lost(velocity), Lost(velocity - _pushed));
            if (lost < Quiet || now - _since > window)
            {
                Restart(velocity, now);
                lost = 0f;
                return 0f;
            }
            float total = Mathf.Max(0f, lost - start) * perSpeed;
            float due = total - _dealt;
            if (due <= 0f) return 0f;
            _dealt = total;
            return due;
        }

        private void Restart(Vector3 velocity, float now)
        {
            _before = velocity;
            _pushed = Vector3.zero;
            _since = now;
            _dealt = 0f;
        }

        /// <summary>How much of the velocity it had is gone, along the way it was going (m/s).</summary>
        private float Lost(Vector3 now)
        {
            float speed = _before.magnitude;
            return speed < 0.01f ? 0f : speed - Vector3.Dot(now, _before / speed);
        }
    }
}
