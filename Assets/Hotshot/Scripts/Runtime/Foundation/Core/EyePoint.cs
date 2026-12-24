using UnityEngine;

namespace Hotshot.Core
{
    /// <summary>
    /// Where something's eyes are, on every machine. Shots, reach and line-of-sight checks start here.
    /// By default that's this transform. Something whose eyes move on their own (the Player's head) calls Follow
    /// every frame instead: on the Player, CharacterSightline does, so shots and reach start where you actually see
    /// from (crouching, leaning, seated).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EyePoint : MonoBehaviour
    {
        private Vector3? _followed;

        /// <summary>The eyes, in world space: the followed point if there is one, otherwise this transform.</summary>
        public Vector3 Position => _followed ?? transform.position;

        /// <summary>Use this world position as the eyes until told otherwise. Call every frame it moves.</summary>
        public void Follow(Vector3 worldPosition) => _followed = worldPosition;

        /// <summary>Back to this transform's position.</summary>
        public void StopFollowing() => _followed = null;
    }
}
