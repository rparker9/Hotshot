using UnityEngine;

namespace Hotshot.Audio
{
    /// <summary>
    /// Plays one-shot sounds (SoundDef) from a fixed pool of AudioSources ("voices").
    /// Local only: every machine plays its own sounds from events it already sees, so nothing here is networked.
    ///
    /// Put it on the AppRoot GameObject so it lives for the whole app, then call AudioService.PlayAt or
    /// AudioService.Play2D from anywhere. A 3D sound further from the listener than its Max Distance isn't played
    /// at all (it would be silent anyway). When every voice is busy, the one that started longest ago is cut off.
    /// Loops (engines, ambience) don't belong here: they go on the thing that makes them.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AudioService : MonoBehaviour
    {
        [Tooltip("How many one-shots can play at once.")]
        [SerializeField, Min(1)] private int voices = 32;

        private static AudioService s_instance;

        private AudioSource[] _sources;
        private float[] _startTimes;
        private AudioListener _listener;   // the active one; changes when the player camera takes over from the menu's

        private void Awake()
        {
            // A second AppRoot (scene reloaded) is about to be destroyed by AppRoot itself: stay out of the way.
            if (s_instance != null && s_instance != this) return;
            s_instance = this;

            _sources = new AudioSource[voices];
            _startTimes = new float[voices];
            for (int i = 0; i < voices; i++)
            {
                var voice = new GameObject($"Voice {i}");
                voice.transform.SetParent(transform, false);

                var source = voice.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.dopplerLevel = 0f;   // otherwise a fast car bends the pitch of every sound around it
                _sources[i] = source;
            }
        }

        private void OnDestroy()
        {
            if (s_instance == this) s_instance = null;
        }

        // Statics survive Play Mode when domain reload is off; start each session clean.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => s_instance = null;

        // ============================================================
        // API
        // ============================================================

        /// <summary>
        /// Play once at a point in the world, using the sound's 3D settings. <paramref name="volume"/> scales the
        /// sound's own volume, for one sound used at different loudness (soft and heavy footsteps).
        /// </summary>
        public static void PlayAt(SoundDef sound, Vector3 position, float volume = 1f) =>
            Play(sound, position, spatial: true, volume);

        /// <summary>Play once with no position, straight into both ears: UI, and your own gunshots.</summary>
        public static void Play2D(SoundDef sound, float volume = 1f) => Play(sound, Vector3.zero, spatial: false, volume);

        private static void Play(SoundDef sound, Vector3 position, bool spatial, float volume)
        {
            if (s_instance == null)
            {
                Debug.LogError("[AudioService] None running: add an AudioService to the AppRoot GameObject.");
                return;
            }
            if (sound == null)
            {
                Debug.LogError("[AudioService] Asked to play a null SoundDef.");
                return;
            }

            if (spatial && !s_instance.InRange(sound, position)) return;
            s_instance.PlayOn(s_instance.FreeVoice(), sound, position, spatial, volume);
        }

        /// <summary>Within the sound's Max Distance of the listener. No active listener = nobody hears it anyway.</summary>
        private bool InRange(SoundDef sound, Vector3 position)
        {
            if (_listener == null || !_listener.isActiveAndEnabled)
                _listener = FindAnyObjectByType<AudioListener>();
            if (_listener == null) return false;

            float max = sound.MaxDistance;
            return (position - _listener.transform.position).sqrMagnitude <= max * max;
        }

        // ============================================================
        // VOICES
        // ============================================================

        /// <summary>A voice that isn't playing, or else the one that started longest ago.</summary>
        private int FreeVoice()
        {
            int oldest = 0;
            for (int i = 0; i < _sources.Length; i++)
            {
                if (!_sources[i].isPlaying) return i;
                if (_startTimes[i] < _startTimes[oldest]) oldest = i;
            }
            return oldest;
        }

        private void PlayOn(int voice, SoundDef sound, Vector3 position, bool spatial, float volume)
        {
            AudioSource source = _sources[voice];
            if (!sound.Apply(source, spatial, volume)) return;

            source.transform.position = position;
            _startTimes[voice] = Time.unscaledTime;
            source.Play();
        }
    }
}
