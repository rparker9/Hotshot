using UnityEngine;

namespace Hotshot.Combat
{
    /// <summary>
    /// One homing projectile's flight (ProjectileSystem asks it for each step's velocity; HomingSettings has the numbers):
    ///   1. Steering: turns toward a point beside the target, as far to the side as its own aim was off (at most Overshoot).
    ///   2. Orbiting, within Pull Distance: pulled toward the target like a satellite, but losing speed and sideways motion,
    ///      so it swings past, circles and sinks in. A well-aimed one just goes in.
    ///   3. Spiralling, with no target (none picked, or it died, vanished or was missed): a corkscrew that widens, each a
    ///      bit different and wavering (Spiral Chaos).
    /// The path is the real one: what you see is what hits. Every machine works it out for its own copy from the same shot,
    /// its chaos included (drawn from the shot's direction, not rolled), so copies only differ as far as their targets do.
    /// </summary>
    internal sealed class HomingFlight
    {
        private const float StepTime = 1f / 60f, OrbitStepTime = 1f / 120f;   // s: the same curve at any frame rate
        private const float WaverLength = 11f;   // m: how far it flies between one waver and the next
        private const float OrbitTilt = 0.1f;   // how much of the aim's up/down error is kept: flat orbits stay off the ground

        private readonly HomingSettings _settings;
        private readonly float _lifetime;
        private Hitbox _target;
        private bool _chasing, _orbiting;
        private Vector3 _beside;       // from the target's middle to the point it steers for

        private Vector3 _line, _right, _up;   // spiralling: around this line
        private float _along, _speed;         // how far along it (m), how fast (m/s)
        private readonly float _phase, _wide, _coil, _seed;   // this bolt's own spiral

        /// <summary>Gone at this age (s): longer with a target, to leave time to circle.</summary>
        public float Life { get; private set; }

        /// <summary>The longest step to take now (s).</summary>
        public float MaxStep => _orbiting ? OrbitStepTime : StepTime;

        public HomingFlight(HomingSettings settings, Vector3 origin, Vector3 direction, float speed, float lifetime, Hitbox target)
        {
            _settings = settings;
            _lifetime = lifetime;
            _target = target;

            // Which way round it spirals from: different for each shot, the same on every machine (the direction is sent).
            // So are its width, how tight it coils (the wide ones looser, or they'd whip round) and which way it turns.
            _phase = Draw(direction, 1f) * Mathf.PI * 2f;
            _seed = Draw(direction, 2f) * 100f;
            float size = Draw(direction, 3f);
            _wide = Mathf.Lerp(1f, Mathf.Lerp(0.4f, 1.5f, size), settings.spiralChaos);
            _coil = Mathf.Lerp(1f, Mathf.Lerp(1.5f, 0.7f, size), settings.spiralChaos);
            if (settings.spiralChaos > 0f && Draw(direction, 4f) < 0.5f) _coil = -_coil;

            if (TryMiddle(out Vector3 middle))
            {
                _chasing = true;
                Life = Mathf.Max(lifetime, settings.orbitTime);

                Vector3 to = middle - origin;
                Vector3 miss = direction * Vector3.Dot(to, direction) - to;   // where its line passes the target
                Vector3 flat = new Vector3(miss.x, miss.y * OrbitTilt, miss.z);
                _beside = flat.normalized * Mathf.Min(miss.magnitude, settings.overshoot);
            }
            else
            {
                Life = lifetime;
                StartSpiral(direction * speed, 0f);
            }
        }

        /// <summary>The velocity for the next step, dt long (at most MaxStep).</summary>
        public Vector3 Next(Vector3 position, Vector3 velocity, float age, float dt)
        {
            if (_chasing)
            {
                if (TryMiddle(out Vector3 middle))
                {
                    Vector3 to = middle - position;
                    if (to.magnitude <= _settings.pullDistance) _orbiting = true;
                    if (_orbiting) return Orbit(to, velocity, dt);
                    if (Vector3.Dot(to, velocity) > 0f)
                        return Vector3.RotateTowards(velocity, (to + _beside).normalized * velocity.magnitude,
                                                     _settings.turnRate * Mathf.Deg2Rad * dt, 0f);
                }
                // Dead, gone, or passed too far off to be pulled in: off along the way it was going, spiralling at once.
                _chasing = false;
                _orbiting = false;
                _target = null;
                Life = Mathf.Min(Life, age + _lifetime);
                StartSpiral(velocity, _settings.spiralAfter);
            }
            return Spiral(dt);
        }

        private Vector3 Orbit(Vector3 to, Vector3 velocity, float dt)
        {
            float distance = to.magnitude;
            if (distance < 0.01f) return velocity;
            Vector3 inward = to / distance;

            velocity += inward * (_settings.pull * dt);
            float speed = velocity.magnitude;
            if (speed > _settings.orbitSpeed)
                velocity *= Mathf.Max(_settings.orbitSpeed, speed * Mathf.Max(0f, 1f - _settings.drag * dt)) / speed;

            // Sideways motion fades, so the circles tighten.
            Vector3 radial = inward * Vector3.Dot(velocity, inward);
            return radial + (velocity - radial) * Mathf.Max(0f, 1f - _settings.settle * dt);
        }

        private void StartSpiral(Vector3 velocity, float along)
        {
            _speed = velocity.magnitude;
            _line = _speed > 0.01f ? velocity / _speed : Vector3.forward;
            Quaternion facing = Quaternion.LookRotation(_line);
            _right = facing * Vector3.right;
            _up = facing * Vector3.up;
            _along = along;
        }

        private Vector3 Spiral(float dt)
        {
            Vector3 before = Around(_along);
            _along += _speed * dt;
            return _line * _speed + (Around(_along) - before) / dt;
        }

        /// <summary>How far off the line it is, this far along it.</summary>
        private Vector3 Around(float along)
        {
            float past = along - _settings.spiralAfter;
            if (past <= 0f) return Vector3.zero;
            float reach = _settings.spiralWidth * 0.5f * Mathf.Clamp01(past / _settings.spiralGrow);
            float chaos = _settings.spiralChaos;

            // Wavering: the width breathes, the turning speeds up and slows, and the middle drifts.
            float radius = reach * _wide * (1f + 0.45f * chaos * Waver(past, 0f));
            float angle = _phase + past / _settings.spiralPitch * _coil * Mathf.PI * 2f + 1.6f * chaos * Waver(past, 10f);
            float drift = reach * 0.6f * chaos;
            return _right * (Mathf.Cos(angle) * radius + Waver(past, 20f) * drift)
                 + _up * (Mathf.Sin(angle) * radius + Waver(past, 30f) * drift);
        }

        /// <summary>Smooth noise along the path, about -1..1, different for each bolt and each use (row).</summary>
        private float Waver(float along, float row) => Mathf.PerlinNoise(along / WaverLength, _seed + row) * 2f - 1f;

        /// <summary>A number 0..1 from the shot's direction: random from shot to shot, the same on every machine.</summary>
        private static float Draw(Vector3 direction, float salt)
        {
            float mix = Mathf.Sin(Vector3.Dot(direction, new Vector3(129.898f, 782.33f, 377.19f)) + salt * 1.7f) * 437.585f;
            return mix - Mathf.Floor(mix);
        }

        /// <summary>The middle of the target's hitbox on this machine. False = none, or it's dead or gone.</summary>
        private bool TryMiddle(out Vector3 middle)
        {
            middle = default;
            if (_target == null || !_target.isActiveAndEnabled || !_target.Collider.enabled ||
                _target.Owner == null || _target.Owner.IsDead) return false;
            middle = _target.Collider.bounds.center;
            return true;
        }
    }
}
