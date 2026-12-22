using UnityEngine;

namespace Hotshot.Characters
{
    /// <summary>
    /// The view of a person playing this character: their camera (PlayerCamera, in the Player assembly). Shared
    /// character code reaches the camera only through this, so it never depends on player-only code, and an
    /// NPC (which has no view) simply has none: CharacterRoot.View is null.
    ///
    /// Only switched on for the local player (ILocalPlayerOnly), so everything here is "your view".
    /// </summary>
    public interface ICharacterView
    {
        /// <summary>Where you see from this frame (the camera), or null before it's set up. The interaction prompt
        /// picks what it looks toward; shots aim from AimView.</summary>
        Transform ViewTransform { get; }

        /// <summary>Where shots aim from this frame: the camera without its jolt (a gun's Jolt Pitch / Jolt Yaw only
        /// moves what you see, never where you hit). Punch and speed shake are still in it. Pose.identity before the
        /// camera is set up (check ViewTransform).</summary>
        Pose AimView { get; }

        /// <summary>Third person around a focus point, pulled in if something's in the way. Call every frame while
        /// it should be active. cut: switch instantly instead of blending. ignore / ignoreRoot: colliders that
        /// mustn't pull the camera in (your own vehicle, your own ragdoll's physics skeleton).</summary>
        void SetThirdPerson(Vector3 focus, float distance, Rigidbody ignore = null, bool cut = false,
                            Transform ignoreRoot = null);

        /// <summary>Back to first person: blends, or switches instantly with cut.</summary>
        void ClearThirdPerson(bool cut = false);

        /// <summary>Places the view for this frame. CharacterRoot calls it, in its frame order.</summary>
        void LateTick();
    }
}
