using UnityEngine;
using UnityEngine.Audio;
using Hotshot.Core;

namespace Hotshot.Audio
{
    /// <summary>
    /// One sound effect: the clips to pick from, how loud and how high, which mixer group it plays through,
    /// and how it carries in 3D. Code plays it with AudioService; all tuning happens on the asset.
    /// </summary>
    [CreateAssetMenu(menuName = "Hotshot/Sound")]
    public sealed class SoundDef : ScriptableObject
    {
        /// <summary>How volume drops with distance. Both reach silence at Max Distance.</summary>
        public enum Rolloff
        {
            /// <summary>Like real sound (volume ∝ 1 / distance), bent down to reach zero at Max Distance.</summary>
            Natural,
            /// <summary>Straight line from full at Min Distance to zero at Max Distance.</summary>
            Linear
        }

        [Tooltip("One is picked at random each time, never the same one twice in a row.")]
        [SerializeField] private AudioClip[] clips = new AudioClip[0];
        [Tooltip("Mixer group this plays through, e.g. SFX/Weapons. Required.")]
        [SerializeField] private AudioMixerGroup output;

        [Header("Variation (picked per play)")]
        [SerializeField, Range(0f, 1f)] private float volumeMin = 0.9f;
        [SerializeField, Range(0f, 1f)] private float volumeMax = 1f;
        [SerializeField, Range(0.1f, 3f)] private float pitchMin = 0.95f;
        [SerializeField, Range(0.1f, 3f)] private float pitchMax = 1.05f;

        [Header("3D (when played at a position)")]
        [Tooltip("Full volume within this distance.")]
        [Unit("m")][SerializeField, Min(0.01f)] private float minDistance = 2f;
        [Tooltip("Silent at and beyond this distance; AudioService doesn't even play it for a listener further away.")]
        [Unit("m")][SerializeField, Min(0.1f)] private float maxDistance = 60f;
        [Tooltip("Natural: fades like real sound, reaching silence at Max Distance. Linear: an even fade.")]
        [SerializeField] private Rolloff rolloff = Rolloff.Natural;

        /// <summary>Beyond this the sound is silent.</summary>
        public float MaxDistance => maxDistance;

        /// <summary>Keys in the Natural curve: enough for a smooth fade, cheap to build.</summary>
        private const int CurveKeys = 12;

        [System.NonSerialized] private int _last = -1;
        [System.NonSerialized] private AnimationCurve _naturalCurve;   // built on first use, rebuilt when edited

        private void OnValidate()
        {
            _naturalCurve = null;
            if (maxDistance <= minDistance)
                Debug.LogWarning($"[SoundDef] {name}: Max Distance must be more than Min Distance.", this);
        }

        /// <summary>
        /// Sets a source up to play this once, at <paramref name="volume"/> times its usual loudness.
        /// False (with an error) if the asset isn't set up.
        /// </summary>
        internal bool Apply(AudioSource source, bool spatial, float volume)
        {
            if (!SetUp(source, spatial)) return false;
            source.volume = Random.Range(volumeMin, volumeMax) * volume;
            source.pitch = Random.Range(pitchMin, pitchMax);
            source.loop = false;
            return true;
        }

        /// <summary>
        /// A loop on this object, playing already but silent: its owner moves the volume, up to full, and it goes with the object. Null
        /// (with an error) if this isn't set up.
        /// </summary>
        /// <param name="full">Volume Max.</param>
        public AudioSource AddLoop(GameObject on, bool spatial, out float full)
        {
            full = 0f;
            var source = on.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.dopplerLevel = 0f;
            if (!SetUpLoop(source, spatial)) return null;
            full = source.volume;
            source.volume = 0f;
            source.Play();
            return source;
        }

        /// <summary>
        /// For a looping source its owner keeps (an engine on a vehicle): picks a clip and applies the output and 3D
        /// settings, set to loop. Volume starts at Volume Max and pitch at 1; the owner moves them from there.
        /// Not through AudioService: the owner plays, follows and stops it. False (with an error) if not set up.
        /// </summary>
        public bool SetUpLoop(AudioSource source, bool spatial)
        {
            if (!SetUp(source, spatial)) return false;
            source.volume = volumeMax;
            source.pitch = 1f;
            source.loop = true;
            return true;
        }

        /// <summary>Clip, output and 3D settings, shared by one-shots and loops.</summary>
        private bool SetUp(AudioSource source, bool spatial)
        {
            if (clips.Length == 0) { Debug.LogError($"[SoundDef] {name}: no clips.", this); return false; }
            if (output == null) { Debug.LogError($"[SoundDef] {name}: no Output mixer group.", this); return false; }

            if (maxDistance <= minDistance)
            {
                Debug.LogError($"[SoundDef] {name}: Max Distance must be more than Min Distance.", this);
                return false;
            }

            AudioClip clip = PickClip();
            if (clip == null) { Debug.LogError($"[SoundDef] {name}: a clip slot is empty.", this); return false; }

            source.clip = clip;
            source.outputAudioMixerGroup = output;
            source.spatialBlend = spatial ? 1f : 0f;
            source.minDistance = minDistance;
            source.maxDistance = maxDistance;
            if (rolloff == Rolloff.Linear)
            {
                source.rolloffMode = AudioRolloffMode.Linear;
            }
            else
            {
                source.rolloffMode = AudioRolloffMode.Custom;
                source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, _naturalCurve ??= BuildNaturalCurve());
            }
            return true;
        }

        /// <summary>
        /// Natural falloff as a custom rolloff curve. Unity's custom curve runs over distance / Max Distance (0..1).
        /// Real sound is v = min / d, which never reaches zero. Shifting and rescaling it,
        ///     v = (min/d - min/max) / (1 - min/max),
        /// keeps v = 1 at Min Distance and makes v = 0 at Max Distance. When Max is much bigger than Min, it's
        /// almost exactly real falloff up close and only bends down near the edge.
        /// </summary>
        private AnimationCurve BuildNaturalCurve()
        {
            float min = minDistance, max = maxDistance;
            float floor = min / max;                 // where real falloff would have stopped
            float scale = 1f / (1f - floor);

            float Volume(float d) => d <= min ? 1f : (min / d - floor) * scale;
            float Slope(float d) => d < min ? 0f : -min / (d * d) * scale * max;   // dv/dx, x = d / max

            var keys = new Keyframe[CurveKeys + 1];
            keys[0] = new Keyframe(0f, 1f, 0f, 0f);
            for (int i = 0; i < CurveKeys; i++)
            {
                // Spaced evenly in log distance from Min to Max, where the curve changes most up close.
                float d = min * Mathf.Pow(max / min, i / (float)(CurveKeys - 1));
                float slope = Slope(d);
                keys[i + 1] = new Keyframe(d / max, Volume(d), i == 0 ? 0f : slope, slope);
            }
            return new AnimationCurve(keys);
        }

        /// <summary>Random clip, skipping the one played last time (when there's more than one).</summary>
        private AudioClip PickClip()
        {
            if (clips.Length == 1) return clips[0];

            // First time: any clip. After that: n-1 choices, shifted past the last one.
            int i = _last < 0 ? Random.Range(0, clips.Length) : Random.Range(0, clips.Length - 1);
            if (_last >= 0 && i >= _last) i++;
            _last = i;
            return clips[i];
        }
    }
}
