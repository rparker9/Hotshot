using UnityEngine;

namespace Hotshot.Player
{
    /// <summary>
    /// Head: hides your own head from your first-person camera, so the camera never ends up inside it.
    ///
    /// ┌──────────────────────────────────────────────────────────────────────────────────────────────┐
    /// │ TODO(head): STOPGAP. The head bone is shrunk to nothing after the eyes are measured, for this │
    /// │ frame's rendering, and put back at the start of the next frame (Update, before the Animator). │
    /// │ Side effect: YOUR OWN SHADOW HAS NO HEAD (other players see you whole). Proper fix: a        │
    /// │ shadows-only copy of the head, or a separate head mesh in CharacterLocomotionAnimation's     │
    /// │ Shadows Only For Owner. Logs a warning once per play so it isn't forgotten.                  │
    /// └──────────────────────────────────────────────────────────────────────────────────────────────┘
    ///
    /// Only in first person, and not while knocked down (the camera orbits the body then and should see it).
    /// Safe because nothing reads the head's scale mid-frame: CharacterSightline measures the eyes before this
    /// shrinks it, the ragdoll copied its colliders off the bones in Awake, and the hitbox isn't on the head.
    /// </summary>
    public sealed partial class PlayerCamera
    {
        /// <summary>Not zero: a zero scale makes the bone's matrix non-invertible.</summary>
        private const float HiddenHeadScale = 0.001f;

        private Transform _hiddenHead;     // the head bone while it's shrunk (null = it isn't)
        private Vector3 _headScale;        // its real scale, to put back
        private bool _warnedHeadless;

        private void Update() => ShowHead();

        /// <summary>End of LateTick, after the camera is placed: shrink the head for this frame's rendering.</summary>
        private void HideHead()
        {
            ShowHead();   // never shrink twice (that would save the shrunk scale as the real one)
            if (IsThirdPersonView) return;
            if (_player.Ragdoll != null && _player.Ragdoll.IsLimp) return;

            Transform head = _player.Locomotion != null ? _player.Locomotion.HeadBone : null;
            if (head == null) return;   // CharacterLocomotionAnimation already logged it

            if (!_warnedHeadless)
            {
                Debug.LogWarning($"[PlayerCamera] TODO(head): {name} hides its head by shrinking the head bone, so YOUR " +
                                 "OWN SHADOW HAS NO HEAD. Stopgap until there's a shadows-only head (PlayerCamera.Head.cs).", this);
                _warnedHeadless = true;
            }

            _hiddenHead = head;
            _headScale = head.localScale;
            head.localScale = _headScale * HiddenHeadScale;
        }

        /// <summary>Put the head back: the start of each frame, and whenever the camera switches off.</summary>
        private void ShowHead()
        {
            if (_hiddenHead == null) return;
            _hiddenHead.localScale = _headScale;
            _hiddenHead = null;
        }
    }
}
