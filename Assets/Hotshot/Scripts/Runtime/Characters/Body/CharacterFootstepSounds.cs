using UnityEngine;
using Hotshot.Audio;
using Hotshot.Core;
using Hotshot.World;

namespace Hotshot.Characters
{
    /// <summary>
    /// Footstep and landing sounds, on every machine. Nothing is networked.
    ///
    /// Steps play when the body animation puts a foot down (CharacterLocomotionAnimation.FootDown), so they match what other
    /// players see and, for you, the head bob (which follows the same clock). Loudness grows with gait (walk,
    /// run, sprint) and crouching is quiet. Landings come from synced CharacterRoot instead: a landing step after
    /// real airtime.
    ///
    /// The sound comes from what's underfoot: the ground's GroundSurface Footsteps, or Default Footsteps where
    /// there's none.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterRoot), typeof(CharacterLocomotionAnimation))]
    public sealed class CharacterFootstepSounds : MonoBehaviour
    {
        [Tooltip("Played on ground with no GroundSurface, or whose surface has no Footsteps. Required.")]
        [SerializeField] private SoundDef defaultFootsteps;
        [Tooltip("What counts as ground when picking the surface sound: Default, plus Vehicle if characters stand on vehicles.")]
        [SerializeField] private LayerMask groundMask = 1;

        [Header("Loudness (times the sound's own volume)")]
        [SerializeField, Range(0f, 1f)] private float crouchVolume = 0.25f;
        [SerializeField, Range(0f, 1f)] private float walkVolume = 0.5f;
        [SerializeField, Range(0f, 1f)] private float runVolume = 0.8f;
        [SerializeField, Range(0f, 1f)] private float sprintVolume = 1f;
        [SerializeField, Range(0f, 1f)] private float landVolume = 1f;

        [Header("Landing")]
        [Tooltip("Only landings after at least this long in the air make a sound, so small bumps don't click.")]
        [Unit("s")][SerializeField, Min(0f)] private float minAirTime = 0.25f;

        /// <summary>How far above the feet the ground ray starts, and how far down it looks (m).</summary>
        private const float RayUp = 0.5f, RayLength = 1f;

        private CharacterRoot _player;
        private CharacterLocomotionAnimation _body;
        private float _airTime;
        private bool _wasGrounded = true;

        private void Awake()
        {
            _player = GetComponent<CharacterRoot>();
            _body = GetComponent<CharacterLocomotionAnimation>();
            if (defaultFootsteps == null)
                Debug.LogError($"[CharacterFootstepSounds] {name}: no Default Footsteps.", this);
        }

        private void OnEnable() => _body.FootDown += OnFootDown;
        private void OnDisable() => _body.FootDown -= OnFootDown;

        /// <summary>The body animation put a foot down (only while walking or running on the ground).</summary>
        private void OnFootDown()
        {
            Step(_player.IsCrouching ? crouchVolume : ByGait(_body.Gait, walkVolume, runVolume, sprintVolume));
        }

        /// <summary>Landings: a step after real airtime. Seated characters never land.</summary>
        private void Update()
        {
            if (_player.IsSeated)
            {
                _wasGrounded = true;   // getting out isn't a landing
                _airTime = 0f;
                return;
            }

            if (!_player.IsGrounded)
            {
                _airTime += Time.deltaTime;
                _wasGrounded = false;
                return;
            }

            if (!_wasGrounded)
            {
                if (_airTime >= minAirTime) Step(landVolume);
                _airTime = 0f;
                _wasGrounded = true;
            }
        }

        /// <summary>Walk value up to walk speed, then blends to run and sprint (gait 1, 2, 3).</summary>
        private static float ByGait(float gait, float walk, float run, float sprint) =>
            gait <= 1f ? walk
            : gait <= 2f ? Mathf.Lerp(walk, run, gait - 1f)
            : Mathf.Lerp(run, sprint, gait - 2f);

        /// <summary>One footstep at the feet, with the sound of whatever is underfoot.</summary>
        private void Step(float volume)
        {
            Vector3 feet = transform.position;
            SoundDef sound = defaultFootsteps;

            if (Physics.Raycast(feet + Vector3.up * RayUp, Vector3.down, out RaycastHit hit, RayLength,
                                groundMask, QueryTriggerInteraction.Ignore))
            {
                feet = hit.point;
                GroundSurface surface = GroundSurface.For(hit.collider);
                if (surface != null && surface.Footsteps != null) sound = surface.Footsteps;
            }

            if (sound != null) AudioService.PlayAt(sound, feet, volume);
        }
    }
}
