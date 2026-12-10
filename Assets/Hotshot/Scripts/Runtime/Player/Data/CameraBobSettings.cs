using UnityEngine;
using UnityEngine.Serialization;
using Hotshot.Core;
using Hotshot.Characters;

namespace Hotshot.Player
{
    /// <summary>
    /// How the first-person camera moves with your body: the footstep bob (your body's own head movement),
    /// a lean when strafing, and a dip when you land. Used by PlayerCameraBob (owner only, cosmetic).
    /// </summary>
    [CreateAssetMenu(menuName = "Hotshot/Camera Bob Settings")]
    public sealed class CameraBobSettings : ScriptableObject
    {
        [Header("Bob (from the body animation)")]
        [Tooltip("Extra share of your body's head movement (position) on top of CharacterSightline's head follow. Its " +
                 "size, timing and shape for walking, running, strafing, backpedalling, crouching and standing still " +
                 "all come from the animations. Roll has its own strength below.")]
        [FormerlySerializedAs("bodyBobStrength")]
        [Range(0f, 2f)] public float strength = 1f;
        [Tooltip("How quickly the camera follows the bob. Lower = softer, more floaty.")]
        [Min(0f)] public float smoothing = 14f;

        [Header("Roll (head tilt)")]
        [Tooltip("Share of the head's tilt on its neck that rolls the camera. Only a real tilt counts: leaning forward " +
                 "and twisting the chest (sprinting, holding a gun) don't.")]
        [Range(0f, 2f)] public float rollStrength = 0.6f;
        [Tooltip("The footstep roll never goes past this, whatever the animation does")]
        [Unit("°")][Min(0f)] public float maxRoll = 1.5f;

        [Header("Sprint")]
        [Tooltip("Share of the footstep bob and roll left at full sprint (1 = all of it, 0 = none). Eases in from run " +
                 "to sprint. Strafe lean and landing dip are unaffected.")]
        [Range(0f, 1f)] public float sprintBob = 0.5f;

        [Header("Strafe Tilt")]
        [Tooltip("Camera roll while moving sideways (leans away from the direction you move)")]
        [Unit("°")] public float strafeRoll = 1.5f;
        [Tooltip("How quickly the tilt follows your input")]
        [Min(0f)] public float strafeRollSmoothing = 6f;

        [Header("Landing")]
        [Tooltip("Falling slower than this on landing causes no dip (a normal step down)")]
        [Unit("m/s")][Min(0f)] public float minLandingSpeed = 2.5f;
        [Tooltip("Dip depth per m/s of fall speed above the minimum")]
        [Unit("m")][Min(0f)] public float dipPerSpeed = 0.015f;
        [Tooltip("Deepest dip, for very hard landings")]
        [Unit("m")][Min(0f)] public float maxDip = 0.15f;
        [Tooltip("The view nods down by this much at the deepest dip")]
        [Unit("°")] public float pitchAtMaxDip = 4f;
        [Unit("s")][Min(0.01f)] public float landingDuration = 0.4f;
        [Tooltip("Shape of the dip over its duration: 0 = no dip, 1 = full dip. Should start and end at 0.")]
        public AnimationCurve landingCurve = new(
            new Keyframe(0f, 0f, 0f, 12f), new Keyframe(0.15f, 1f), new Keyframe(1f, 0f, 0f, 0f));
    }
}
