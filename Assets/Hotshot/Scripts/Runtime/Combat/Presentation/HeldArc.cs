using System.Collections.Generic;
using UnityEngine;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>
    /// The Arc Chainer's stream, on every machine: one unbroken line of lightning from the muzzle you see, for as long as shots
    /// keep coming (ArcShot feeds it each one; there's no synced trigger, so it stays on for the shot's FiringSettings.Lasting).
    ///   - On a target, its far end holds onto them. The near end leaves along the barrel, so it bows as you turn away.
    ///   - Loose, its far end trails behind the aim (Follow) and thrashes over whatever it touches.
    ///   - It grows with the barrel's spin, from the shot's Start Look to its full look.
    /// Looks only: who's struck is ArcShot's. One per shooter (Of); it goes when the shooter does.
    /// </summary>
    [DefaultExecutionOrder(110)]   // LateUpdate: after the gun and the bodies have moved
    public sealed class HeldArc : MonoBehaviour
    {
        private const float FadeIn = 0.03f, FadeOut = 0.12f;   // s
        private const float JumpTime = 0.035f;    // s: how fast the far end leaps to a new target
        private const float Thrash = 5f;          // degrees either way, loose
        private const float ThrashSpeed = 2.6f;
        private const float Crawl = 0.8f;         // m: how far it wanders over a target
        private const float Leave = 0.5f;         // share of the length it leaves along the barrel for
        private const float LightRange = 2.5f, LightAhead = 0.05f;   // m
        private static readonly Color LightColor = new(0.35f, 0.65f, 1f);
        private const float Grow = 1.5f;          // a second, at most: evens out the steps between shots
        private const float DimLeast = 0.45f;     // how bright the thinnest stream would be
        private const float SpitLife = 0.09f, ForkLife = 0.08f;

        private static readonly Dictionary<Transform, HeldArc> s_byShooter = new();

        private Transform _root;
        private IShooter _shooter;
        private ArcShot _shot;
        private WeaponDefinition _def;
        private Elements _target;
        private ArcStream _stream;
        private Light _light;
        private Vector3 _way, _slip;   // way: where the loose end points, trailing the aim. Slip: what's left of a leap
        private Vector3 _scorched = Vector3.positiveInfinity;
        private bool _leaps;
        private float _until, _level, _power, _seed, _spitDue, _forkDue;

        /// <summary>Where the far end is.</summary>
        public Vector3 End { get; private set; }
        public Vector3 Normal { get; private set; }
        /// <summary>The far end is on something (not in the air).</summary>
        public bool Lands { get; private set; }
        /// <summary>What the loose end is on, or null (a target, or the air).</summary>
        public Collider On { get; private set; }

        /// <summary>Time for another scorch mark: the far end is this far from the last one (m), which it then remembers.</summary>
        public bool Scorches(float every)
        {
            if ((End - _scorched).sqrMagnitude < every * every) return false;
            _scorched = End;
            return true;
        }

        private bool Firing => Time.time < _until;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => s_byShooter.Clear();

        /// <summary>This shooter's stream, made the first time they fire one.</summary>
        public static HeldArc Of(Transform shooter)
        {
            if (s_byShooter.TryGetValue(shooter, out HeldArc arc) && arc != null) return arc;
            arc = new GameObject($"{shooter.name} Arc").AddComponent<HeldArc>();
            arc._root = shooter;
            arc._seed = Random.value * 100f;
            arc._light = new GameObject("Light").AddComponent<Light>();
            arc._light.transform.SetParent(arc.transform, false);
            arc._light.type = LightType.Point;
            arc._light.color = LightColor;
            arc._light.range = LightRange;
            arc._light.shadows = LightShadows.None;
            arc._light.enabled = false;
            s_byShooter[shooter] = arc;
            return arc;
        }

        /// <summary>Who this shooter's stream is on now, or null.</summary>
        public static Elements TargetOf(Transform shooter) =>
            s_byShooter.TryGetValue(shooter, out HeldArc arc) && arc != null && arc.Firing ? arc._target : null;

        /// <summary>One shot: start the stream or keep it on, onto this target (null = loose).</summary>
        public void Feed(ArcShot shot, WeaponDefinition def, IShooter shooter, Elements target)
        {
            bool fresh = _level <= 0f;
            if (_stream == null || _shot != shot)
            {
                if (_stream != null) Destroy(_stream.gameObject);
                if (shot.bolt != null) _stream = ArcStream.Make(shot.bolt, "Stream", transform);   // none: WeaponDefinition's OnValidate says so
            }
            _shot = shot;
            _def = def;
            _shooter = shooter;
            _until = Time.time + shooter.FiringLasts;
            if (fresh)
            {
                _way = shooter.AimDirection;
                _slip = Vector3.zero;
                _power = Power();
            }
            _leaps = !fresh && target != _target;
            _target = target;
            Aim(0f);
        }

        private void LateUpdate()
        {
            if (_root == null)
            {
                Destroy(gameObject);
                return;
            }
            float dt = Time.deltaTime;
            _level = Mathf.MoveTowards(_level, Firing ? 1f : 0f, dt / (Firing ? FadeIn : FadeOut));
            if (_shot == null || _stream == null) return;
            if (_level <= 0f)
            {
                _stream.Hide();
                _light.enabled = false;
                _target = null;
                return;
            }

            if (Firing) _power = Mathf.MoveTowards(_power, Power(), Grow * dt);
            Aim(dt);
            Vector3 from = _shooter.MuzzlePosition;
            float length = Vector3.Distance(from, End);
            _stream.Draw(from, _shooter.AimDirection * (length * Leave), End, _shot.width * _power, _shot.writhe * _power,
                         _level * Mathf.Lerp(DimLeast, 1f, _power), Lands);
            _light.enabled = _shot.light > 0f;
            _light.intensity = _shot.light * _power * _level * Random.Range(0.6f, 1f);
            _light.transform.position = from + _shooter.AimDirection * LightAhead;
            if (Firing) Spit(from, dt);
        }

        /// <summary>How much of its full look the stream should have at the barrel's spin now.</summary>
        private float Power() => Mathf.Lerp(_shot.startLook, 1f, _shooter.Spin);

        /// <summary>Where the far end is now.</summary>
        private void Aim(float dt)
        {
            Vector3 eye = _shooter.EyePosition;
            Vector3 goal;
            float time = Time.time % 1000f * ThrashSpeed;
            var wander = new Vector3(Wave(time, 0f), Wave(time, 10f), Wave(time, 20f));
            On = null;
            if (_target != null)
            {
                Vector3 from = _shooter.MuzzlePosition;
                goal = _target.Surface(from + wander * Crawl);
                Normal = goal == from ? Vector3.up : (from - goal).normalized;
                Lands = true;
                if (goal != eye) _way = (goal - eye).normalized;   // let go, it starts from here
            }
            else
            {
                _way = Vector3.Slerp(_way, _shooter.AimDirection, 1f - Mathf.Exp(-_shot.follow * dt)).normalized;
                Vector3 thrown = Quaternion.Euler(wander * Thrash) * _way;
                float range = _def.damage.range;
                Lands = ShotQuery.Cast(eye, thrown, 0f, range, _shooter.HitMask, _root, _shooter.Vehicle, out RaycastHit hit);
                goal = Lands ? hit.point : eye + thrown * range;
                Normal = Lands ? hit.normal : -thrown;
                On = Lands ? hit.collider : null;
            }

            if (_leaps) _slip = End - goal;
            _leaps = false;
            _slip *= Mathf.Exp(-dt / JumpTime);
            End = goal + _slip;
        }

        private float Wave(float time, float offset) => (Mathf.PerlinNoise(time, _seed + offset) - 0.5f) * 2f;

        /// <summary>Small arcs off the muzzle, and forks off the stream. They ride with the shooter (on a moving truck).</summary>
        private void Spit(Vector3 from, float dt)
        {
            Vector3 ahead = _shooter.AimDirection;
            _spitDue = Mathf.Min(_spitDue + _shot.crackle / _def.firing.interval * _power * dt, 4f);
            for (; _spitDue >= 1f; _spitDue -= 1f)
                ArcBolt.Play(_shot.bolt, from, from + (ahead + Random.insideUnitSphere).normalized * Random.Range(0.2f, 0.5f),
                             _shot.width * _power * 0.3f, SpitLife, _root);
            _forkDue = Mathf.Min(_forkDue + _shot.forks * _power * dt, 4f);
            for (; _forkDue >= 1f; _forkDue -= 1f)
            {
                Vector3 spot = _stream.Spot(out Vector3 way);
                ArcBolt.Play(_shot.bolt, spot, spot + (way + Random.insideUnitSphere).normalized * Random.Range(0.4f, 1.3f),
                             _shot.width * _power * 0.4f, ForkLife, _root);
            }
        }

        private void OnDestroy()
        {
            if (_root is not null && s_byShooter.TryGetValue(_root, out HeldArc arc) && ReferenceEquals(arc, this)) s_byShooter.Remove(_root);
        }
    }
}
