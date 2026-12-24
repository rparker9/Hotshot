using UnityEngine;
using Hotshot.Audio;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// How the spear looks and sounds, on every machine: two strands of plasma twisted into a two-pronged fork (Hotshot/Longinus). It
    /// flares as it runs someone through, streaks as it drags them, and brightens with each one more. It slams into a wall with a ring
    /// and glowing cracks, quivers, then pulses, drips sparks, and dims and flickers as its hold runs out. Then it breaks up.
    /// Nothing is sent for it but what it's in, how many it holds and when it lets go.
    /// </summary>
    public sealed partial class LonginusSpear
    {
        private const float Sunk = 0.2f;          // m of its tip in what it's stuck in, so the fork stays in sight
        private const float DimsFor = 3f;         // s before it lets go
        private const float Dimmest = 0.25f;      // share of its glow, at the end
        private const float Pulse = 0.6f;         // Hz
        private const float News = 1f;            // s: older than that, someone joined later: it isn't shown happening
        private const float SnapsFrom = 1f;       // s it still had to hold: lost sooner, they were torn off it
        private const float TurnSpeed = 540f;     // °/s, while it carries
        private const float Quiver = 5f, QuiverSpeed = 75f, QuiverFade = 6f;   // °, rad/s, 1/s: after the slam
        private const float EffectLife = 6f;      // s, at most

        private static readonly int GlowId = Shader.PropertyToID("_Glow");
        private static readonly int WholeId = Shader.PropertyToID("_Whole");

        [Header("Looks")]
        [Tooltip("The spear, a child pointing along +Z with its tip 0.6 m ahead. It's moved along as more are caught, so its tip stays ahead of them.")]
        [SerializeField] private Transform body;
        [Tooltip("The spear's mesh, under Body, with a Hotshot/Longinus material.")]
        [SerializeField] private Renderer skin;
        [Tooltip("Its light, a child. Empty = none.")]
        [SerializeField] private Light glow;
        [Tooltip("How bright the light is.")]
        [SerializeField, Min(0f)] private float brightness = 3f;
        [Tooltip("The streaks behind it, a child: on while it carries someone. Empty = none.")]
        [SerializeField] private GameObject wake;
        [Tooltip("Sparks dripping off it, a child, while it's stuck. Looping. Empty = none.")]
        [SerializeField] private ParticleSystem drip;

        [Header("Effects")]
        [Tooltip("Running someone through. Its +Z is the way it flies.")]
        [SerializeField] private GameObject pierce;
        [Tooltip("Into a wall, the ground or the vehicle. Its +Z is out of the surface.")]
        [SerializeField] private GameObject slam;
        [Tooltip("Someone torn off it before their time.")]
        [SerializeField] private GameObject snap;
        [Tooltip("The spear breaking up as it goes, drawn along it.")]
        [SerializeField] private GameObject breaks;

        [Header("Sounds")]
        [Tooltip("Running someone through.")]
        [SerializeField] private SoundDef pierceSound;
        [Tooltip("Into a wall, the ground or the vehicle.")]
        [SerializeField] private SoundDef slamSound;
        [Tooltip("Loops while it's there. Use a clip that loops cleanly.")]
        [SerializeField] private SoundDef hum;
        [Tooltip("The spear breaking up as it goes.")]
        [SerializeField] private SoundDef breakSound;

        private MaterialPropertyBlock _block;
        private AudioSource _humming;
        private Vector3 _bodyPlace;
        private float _humVolume, _along, _turn, _seed, _slammed;
        private int _held;            // as last shown
        private float _hadLeft;       // s, as last shown
        private bool _landed, _begun;

        /// <summary>Every machine: how long until it lets go (s).</summary>
        private float HoldLeft => (float)(_ends.Value - NetworkManager.ServerTime.Time);

        private void BeginLooks()
        {
            _block = new MaterialPropertyBlock();
            _seed = Random.value * 100f;
            if (body != null) _bodyPlace = body.localPosition;
            else Debug.LogError($"[LonginusSpear] {name}: no Body, so the spear can't be placed. Assign the child with its mesh on the prefab.", this);
            if (skin == null) Debug.LogError($"[LonginusSpear] {name}: no Skin, so its glow never changes. Assign the mesh under Body on the prefab.", this);

            if (hum == null) return;   // OnValidate says so
            _humming = gameObject.AddComponent<AudioSource>();
            _humming.playOnAwake = false;
            _humming.dopplerLevel = 0f;
            _humVolume = hum.SetUpLoop(_humming, spatial: true) ? _humming.volume : 0f;   // SoundDef logged why
            if (_humVolume > 0f) _humming.Play();
        }

        private void ShowLooks(in Shown shown)
        {
            float dt = Time.deltaTime;
            bool carrying = shown.Carrying || _chasing;   // a client's hasn't got to the wall yet
            bool news = NetworkManager.ServerTime.Time - shown.At < News;
            Vector3 way = transform.forward;

            if (shown.Holds > _held)
            {
                if (news) Show(pierce, transform.position + way * shown.Reach, Quaternion.LookRotation(way), pierceSound);
            }
            else if (shown.Holds < _held && _landed && _hadLeft > SnapsFrom)
                Show(snap, transform.position, transform.rotation, null);
            _held = shown.Holds;

            if (!carrying && !_landed)
            {
                _landed = true;
                if (news && shown.Hard)
                {
                    _slammed = Time.time;
                    Vector3 normal = shown.Normal.sqrMagnitude > 0.01f ? shown.Normal : -way;
                    if (!shown.Place.TryPlace(out Vector3 at, out _)) at = transform.position;   // on the host it's still easing there
                    GameObject shownSlam = Show(slam, at + way * shown.Surface, Quaternion.LookRotation(normal), slamSound);
                    if (shownSlam != null && shown.Place.OnBody) FxPool.Follow(shownSlam, transform);   // the vehicle drives on with its cracks
                }
            }
            _hadLeft = _landed ? HoldLeft : 0f;

            float left = _landed ? Mathf.Clamp01(_hadLeft / DimsFor) : 1f;   // 1 until it starts to go
            float light = 1f + 0.35f * Mathf.Max(0, shown.Holds - 1);
            if (_landed)
            {
                light *= 0.85f + 0.15f * Mathf.Sin(Time.time * Pulse * 2f * Mathf.PI + _seed);
                light *= Mathf.Lerp(Dimmest, 1f, left);
                if (Mathf.PerlinNoise(Time.time * 14f, _seed) < (1f - left) * 0.6f) light *= 0.4f;   // flickers, more and more
            }

            if (body != null)
            {
                float along = shown.Reach + 0.45f - Tip;   // carrying: its tip a little ahead of the last one
                if (!carrying) along = shown.Surface + Sunk - Tip;
                _along = _begun ? Mathf.Lerp(_along, along, 1f - Mathf.Exp(-25f * dt)) : along;
                if (carrying) _turn = Mathf.Repeat(_turn + TurnSpeed * dt, 360f);
                float since = Time.time - _slammed;
                float bend = _slammed > 0f ? Quiver * Mathf.Exp(-QuiverFade * since) * Mathf.Sin(QuiverSpeed * since) : 0f;
                body.SetLocalPositionAndRotation(_bodyPlace + Vector3.forward * _along, Quaternion.Euler(bend, 0f, 0f) * Quaternion.Euler(0f, 0f, _turn));
            }
            _begun = true;

            if (skin != null)
            {
                _block.SetFloat(GlowId, light);
                _block.SetFloat(WholeId, left);
                skin.SetPropertyBlock(_block);
            }
            if (glow != null) glow.intensity = brightness * light;
            if (wake != null && wake.activeSelf != carrying) wake.SetActive(carrying);
            if (drip != null && drip.isEmitting == carrying)
            {
                if (carrying) drip.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                else drip.Play();
            }
            if (_humming != null) _humming.volume = _humVolume * Mathf.Min(1f, light);
        }

        /// <summary>It breaks up, where this machine has it.</summary>
        private void EndLooks()
        {
            if (NetworkManager == null || NetworkManager.ShutdownInProgress) return;
            Show(breaks, body != null ? body.position : transform.position, transform.rotation, breakSound);
        }

        private static GameObject Show(GameObject effect, Vector3 at, Quaternion turn, SoundDef sound)
        {
            if (sound != null) AudioService.PlayAt(sound, at);
            return effect != null ? FxPool.Play(effect, at, turn, life: EffectLife) : null;   // OnValidate says so
        }

        private void OnValidate()
        {
            string missing = (body == null ? "Body, " : "") + (skin == null ? "Skin, " : "") + (pierce == null ? "Pierce, " : "") + (slam == null ? "Slam, " : "") +
                             (snap == null ? "Snap, " : "") + (breaks == null ? "Breaks, " : "");
            if (missing != "") Debug.LogWarning($"[LonginusSpear] {name}: no {missing.TrimEnd(',', ' ')}, so that doesn't show. Assign it under Looks or Effects.", this);
            string silent = (pierceSound == null ? "Pierce Sound, " : "") + (slamSound == null ? "Slam Sound, " : "") + (hum == null ? "Hum, " : "") +
                            (breakSound == null ? "Break Sound, " : "");
            if (silent != "") Debug.LogWarning($"[LonginusSpear] {name}: no sound in {silent.TrimEnd(',', ' ')}. Assign them under Sounds.", this);
        }
    }
}
