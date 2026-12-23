using System.Collections.Generic;
using UnityEngine;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>
    /// The Supercritical's beam, on every machine: one unbroken line from the muzzle you see to whatever the shooter aims at,
    /// for as long as shots keep coming (HeatShot feeds it each one; there's no synced trigger, so it stays on for the shot's
    /// FiringSettings.Lasting). It whitens with what it's on. Looks only, except that the SERVER asks it how long the beam has
    /// been held on one spot of ground (ServerLights). One per shooter (Of); it goes when the shooter does.
    /// </summary>
    [DefaultExecutionOrder(110)]   // LateUpdate: after the gun and the bodies have moved
    public sealed class HeldBeam : MonoBehaviour
    {
        private const float FadeIn = 0.05f, FadeOut = 0.12f;   // s
        private const float ColdLook = 0.25f;     // how hot the beam looks on something cold
        private const float LightRange = 4f, LightOff = 0.15f;   // m
        private const float SameSpot = 0.6f;      // m: still held on one spot of ground
        private const float DwellToLight = 0.4f;  // s held on it before it burns
        private static readonly Color Red = new(1f, 0.2f, 0.04f), White = new(1f, 0.85f, 0.6f);
        private static readonly int HeatId = Shader.PropertyToID("_Heat");
        private static readonly int FadeId = Shader.PropertyToID("_Fade");
        private static readonly int LengthId = Shader.PropertyToID("_Length");

        private static readonly Dictionary<Transform, HeldBeam> s_byShooter = new();

        private Transform _root;
        private IShooter _shooter;
        private HeatShot _shot;
        private WeaponDefinition _def;
        private LineRenderer _line;
        private MaterialPropertyBlock _block;
        private Light _light;
        private float _until, _level, _heat;

        private Vector3 _spot, _lit;                       // server: the ground it's on, and the last fire it lit
        private float _spotSince, _spotSeen = float.NegativeInfinity, _litUntil;

        /// <summary>Where the far end is.</summary>
        public Vector3 End { get; private set; }
        public Vector3 Normal { get; private set; }
        /// <summary>What the far end is on, or null (the air).</summary>
        public Collider On { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => s_byShooter.Clear();

        /// <summary>This shooter's beam, made the first time they fire one.</summary>
        public static HeldBeam Of(Transform shooter)
        {
            if (s_byShooter.TryGetValue(shooter, out HeldBeam beam) && beam != null) return beam;
            beam = new GameObject($"{shooter.name} Beam").AddComponent<HeldBeam>();
            beam._root = shooter;
            beam._block = new MaterialPropertyBlock();
            beam._line = beam.gameObject.AddComponent<LineRenderer>();
            beam._line.useWorldSpace = true;
            beam._line.positionCount = 2;
            beam._line.textureMode = LineTextureMode.Stretch;
            beam._line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            beam._line.receiveShadows = false;
            beam._line.enabled = false;
            beam._light = new GameObject("Light").AddComponent<Light>();
            beam._light.transform.SetParent(beam.transform, false);
            beam._light.type = LightType.Point;
            beam._light.range = LightRange;
            beam._light.shadows = LightShadows.None;
            beam._light.enabled = false;
            s_byShooter[shooter] = beam;
            return beam;
        }

        /// <summary>One shot: start the beam or keep it on.</summary>
        public void Feed(HeatShot shot, WeaponDefinition def, IShooter shooter)
        {
            _shot = shot;
            _def = def;
            _shooter = shooter;
            _line.sharedMaterial = shot.beam;
            _until = Time.time + shooter.FiringLasts;
            Aim();
        }

        /// <summary>SERVER: the beam is on this ground now. True when it has been held there long enough to leave a fire, not
        /// again until that one has nearly burnt out or the beam has moved on.</summary>
        public bool ServerLights(Vector3 at, ElementSettings settings)
        {
            float now = Time.time;
            bool same = now - _spotSeen < 1f && (at - _spot).sqrMagnitude < SameSpot * SameSpot;
            if (!same)
            {
                _spot = at;
                _spotSince = now;
            }
            _spotSeen = now;
            if (now - _spotSince < DwellToLight) return false;
            if (now < _litUntil && (at - _lit).sqrMagnitude < settings.groundFireGap * settings.groundFireGap) return false;
            _lit = at;
            _litUntil = now + settings.groundFireTime * 0.8f;
            return true;
        }

        private void LateUpdate()
        {
            if (_root == null)
            {
                Destroy(gameObject);
                return;
            }
            if (_shot == null) return;
            bool firing = Time.time < _until;
            _level = Mathf.MoveTowards(_level, firing ? 1f : 0f, Time.deltaTime / (firing ? FadeIn : FadeOut));
            _line.enabled = _level > 0f && _shot.beam != null;
            _light.enabled = _level > 0f && _shot.light > 0f && On != null;
            if (_level <= 0f)
            {
                _heat = 0f;
                return;
            }

            Aim();
            Elements on = On != null ? Elements.Of(On) : null;
            _heat = Mathf.MoveTowards(_heat, on != null ? on.Glow : 0f, 2f * Time.deltaTime);

            Vector3 from = _shooter.MuzzlePosition;
            _line.SetPosition(0, from);
            _line.SetPosition(1, End);
            _line.widthMultiplier = _shot.width * Mathf.Lerp(0.8f, 1.4f, _heat) * Random.Range(0.92f, 1.08f);
            _block.SetFloat(HeatId, Mathf.Lerp(ColdLook, 1f, _heat));
            _block.SetFloat(FadeId, _level);
            _block.SetFloat(LengthId, Vector3.Distance(from, End));
            _line.SetPropertyBlock(_block);

            _light.transform.position = End + Normal * LightOff;
            _light.color = Color.Lerp(Red, White, _heat);
            _light.intensity = _shot.light * _level * Mathf.Lerp(0.4f, 1f, _heat) * Random.Range(0.8f, 1f);
        }

        /// <summary>Where the far end is now: every machine works it out from the shooter's aim, between shots too.</summary>
        private void Aim()
        {
            Vector3 eye = _shooter.EyePosition, way = _shooter.AimDirection;
            bool lands = _shot.Cast(_def, _shooter, eye, way, out RaycastHit hit);
            End = lands ? hit.point : eye + way * _def.damage.range;
            Normal = lands ? hit.normal : -way;
            On = lands ? hit.collider : null;
        }

        private void OnDestroy()
        {
            if (_root is not null && s_byShooter.TryGetValue(_root, out HeldBeam beam) && ReferenceEquals(beam, this)) s_byShooter.Remove(_root);
        }
    }
}
