using System.Collections.Generic;
using UnityEngine;
using Hotshot.Audio;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// How a charge looks and sounds, on every machine: a lump of molten eco in a dark crust (Hotshot/Pressure Charge). It splats and
    /// springs back; its cracks widen from red to white, its pulse quickens, and in the last second it shakes, shines and screams steam.
    /// Exploding, it whips a streak into each charge it feeds, which jumps and swells. Each machine works that out by the server's own
    /// rule (Feeds): nothing is sent for it.
    /// </summary>
    public sealed partial class StickyCharge
    {
        private const float Final = 1f;            // s: the last stretch, with jets, light and shaking
        private const float FinalHeat = 0.6f;      // how hot its cracks are as that starts, 0 to 1
        private const float BurstLife = 5f;        // s
        private const float ShowsFrom = 0.5f;      // s before its time: gone sooner than that, it didn't explode (the game shut down)
        private const float FinishFrom = 0.6f;     // how fed it has to be for the big finish, 0 to 1
        private const float SlowPulse = 1.3f, FastPulse = 9f;     // Hz
        private const float Shake = 0.012f;        // m, at the very end
        private const float SpringSpeed = 34f, SpringFade = 9f;   // rad/s, 1/s: the splat and each jump as it's fed
        private static readonly Color LightRed = new(1f, 0.2f, 0.05f), LightWhite = new(1f, 0.75f, 0.45f);

        private static readonly int HeatId = Shader.PropertyToID("_Heat");
        private static readonly int FedId = Shader.PropertyToID("_Fed");
        private static readonly int PulseId = Shader.PropertyToID("_Pulse");
        private static readonly int SeedId = Shader.PropertyToID("_Seed");
        private static readonly List<StickyCharge> Shown = new();   // every machine

        [Header("Looks")]
        [Tooltip("The charge itself, a child: a ball with a Hotshot/Pressure Charge material.")]
        [SerializeField] private Renderer body;
        [Tooltip("How much it swells by the end, besides what the pressure adds. 0.5 = half again as big.")]
        [SerializeField, Range(0f, 2f)] private float swell = 0.3f;
        [Tooltip("Its light, a child: on in its last second only, so a pile of charges stays cheap. Empty = none.")]
        [SerializeField] private Light glow;
        [Tooltip("How bright the light gets.")]
        [SerializeField, Min(0f)] private float brightest = 5f;
        [Tooltip("Wisps of steam, a child, from halfway. Looping. Empty = none.")]
        [SerializeField] private ParticleSystem steam;
        [Tooltip("Jets of steam, a child, in its last second. Looping. Empty = none.")]
        [SerializeField] private ParticleSystem jets;
        [Tooltip("The streak it whips into each charge it feeds. Empty = none.")]
        [SerializeField] private Tracer feed;

        [Header("Exploding")]
        [Tooltip("The explosion. Every system's Scaling Mode must be Hierarchy.")]
        [SerializeField] private GameObject burst;
        [Tooltip("The blast radius that effect is drawn for: it's scaled to the real one.")]
        [Unit("m")][SerializeField, Min(0.1f)] private float burstDrawnFor = 2.5f;
        [Tooltip("As well as that, for one that's been fed a lot. Scaling Mode Hierarchy too. Empty = none.")]
        [SerializeField] private GameObject finish;
        [Tooltip("The blast radius that one is drawn for.")]
        [Unit("m")][SerializeField, Min(0.1f)] private float finishDrawnFor = 5f;

        [Header("Sounds")]
        [Tooltip("The bang. A fed charge's is louder.")]
        [SerializeField] private SoundDef burstSound;
        [Tooltip("The bang of one that's been fed a lot. Empty = the usual one.")]
        [SerializeField] private SoundDef finishSound;
        [Tooltip("Loops while it burns down, louder and louder. Use a clip that loops cleanly. Empty = silent.")]
        [SerializeField] private SoundDef hiss;

        private MaterialPropertyBlock _block;
        private AudioSource _hissing;
        private Vector3 _bodyScale, _bodyPlace;
        private float _hissVolume, _phase, _seed, _size;
        private float _sprung, _spring;   // s since the last splat or jump; how hard it was (below 0 = flat, above = tall)

        /// <summary>Every machine: how far it's been fed, 0 to 1.</summary>
        private float FedShare => most > 1f ? Mathf.Clamp01((Pressure - 1f) / (most - 1f)) : 0f;

        private void BeginLooks()
        {
            Shown.Add(this);
            _block = new MaterialPropertyBlock();
            _seed = Random.value * 40f;
            _size = 1f;
            _spring = -0.75f;   // it lands flat
            if (body == null)
                Debug.LogError($"[StickyCharge] {name}: no Body, so the charge is invisible. Assign the child with its mesh on the prefab.", this);
            else
            {
                _bodyScale = body.transform.localScale;
                _bodyPlace = body.transform.localPosition;
            }
            if (glow != null) glow.enabled = false;

            if (hiss == null) return;   // OnValidate says so
            _hissing = gameObject.AddComponent<AudioSource>();
            _hissing.playOnAwake = false;
            _hissing.dopplerLevel = 0f;
            _hissVolume = hiss.SetUpLoop(_hissing, spatial: true) ? _hissing.volume : 0f;   // SoundDef logged why
            _hissing.volume = 0f;
            if (_hissVolume > 0f) _hissing.Play();
        }

        private void ShowLooks()
        {
            float dt = Time.deltaTime;
            float final = Mathf.Clamp01(1f - Left / Final);   // 0 until its last second, 1 as it blows
            float heat = final > 0f ? Mathf.Lerp(FinalHeat, 1f, final)
                                    : FinalHeat * Mathf.Clamp01(_age / Mathf.Max(0.01f, fuse - Final));
            _phase += Mathf.Lerp(SlowPulse, FastPulse, heat * heat) * dt;
            float pulse = 0.5f + 0.5f * Mathf.Sin(_phase * 2f * Mathf.PI);
            pulse *= pulse;

            if (body != null)
            {
                _sprung += dt;
                float along = 1f + _spring * Mathf.Exp(-SpringFade * _sprung) * Mathf.Cos(SpringSpeed * _sprung);
                along = Mathf.Max(0.2f, along);
                float across = 1f / Mathf.Sqrt(along);   // the same volume
                _size = Mathf.Lerp(_size, 0.7f + 0.3f * Pressure + 0.25f * FedShare, 1f - Mathf.Exp(-14f * dt));
                float size = _size * (1f + swell * heat);
                body.transform.localScale = Vector3.Scale(_bodyScale, new Vector3(across, across, along)) * size;
                body.transform.localPosition = _bodyPlace + Random.insideUnitSphere * (Shake * final * final);

                _block.SetFloat(HeatId, heat);
                _block.SetFloat(FedId, FedShare);
                _block.SetFloat(PulseId, pulse);
                _block.SetFloat(SeedId, _seed);
                body.SetPropertyBlock(_block);
            }

            if (glow != null)
            {
                glow.enabled = final > 0f;
                glow.color = Color.Lerp(LightRed, LightWhite, final);
                glow.intensity = brightest * final * (0.6f + 0.4f * pulse);
            }
            Run(steam, heat >= FinalHeat * 0.5f && final <= 0f);
            Run(jets, final > 0f);
            if (_hissing != null) _hissing.volume = _hissVolume * (0.1f + 0.9f * heat * heat);
        }

        private static void Run(ParticleSystem system, bool on)
        {
            if (system == null || system.isEmitting == on) return;
            if (on) system.Play();
            else system.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }

        /// <summary>Another's explosion went into it: it jumps, and is bigger from now on.</summary>
        private void Jump()
        {
            _sprung = 0f;
            _spring = 0.55f;
            _phase = 0.25f;   // bright, right away
        }

        /// <summary>Gone: it exploded, where this machine has it.</summary>
        private void EndLooks()
        {
            Shown.Remove(this);
            if (Left > ShowsFrom || (NetworkManager != null && NetworkManager.ShutdownInProgress)) return;

            Vector3 at = transform.position;
            foreach (StickyCharge other in Shown)
            {
                if (!Feeds(other)) continue;
                other.Jump();
                if (feed != null) FxPool.Play(feed, at, Quaternion.identity).Init(at, other.transform.position);
            }

            bool big = FedShare >= FinishFrom;
            Explode(burst, burstDrawnFor);
            if (big) Explode(finish, finishDrawnFor);
            SoundDef bang = big && finishSound != null ? finishSound : burstSound;
            if (bang != null) AudioService.PlayAt(bang, at, Mathf.Lerp(0.6f, 1f, FedShare));
        }

        private void Explode(GameObject effect, float drawnFor)
        {
            if (effect == null) return;   // OnValidate says so
            GameObject shown = FxPool.Play(effect, transform.position, transform.rotation, life: BurstLife);   // +Z is out of the surface
            shown.transform.localScale *= Reach / drawnFor;
        }

        private void OnValidate()
        {
            if (body == null) Debug.LogWarning($"[StickyCharge] {name}: no Body, so it's invisible. Assign the child with its mesh.", this);
            if (burst == null) Debug.LogWarning($"[StickyCharge] {name}: no Burst, so nothing shows as it explodes. Assign FX_Pressure Burst.", this);
            string silent = (burstSound == null ? "Burst Sound, " : "") + (finishSound == null ? "Finish Sound (it uses Burst Sound), " : "") +
                            (hiss == null ? "Hiss, " : "");
            if (silent != "") Debug.LogWarning($"[StickyCharge] {name}: no sound in {silent.TrimEnd(',', ' ')}. Assign them under Sounds.", this);
        }
    }
}
