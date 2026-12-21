using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// EVERY BODY, presentation: the body's sightline, where its eyes are and which way they look. One answer
    /// for every machine, so what follows it looks the same to everyone:
    ///   - CharacterWeaponPose holds the gun relative to it,
    ///   - head aim (CharacterSightline.HeadAim.cs) turns the head along it,
    ///   - PlayerCamera (your own body) puts your camera at the eyes;
    ///   - the EyePoint follows the eyes, so shots and reach start where you see from (crouching, seated...).
    ///     Every machine does this for every body, so the server checks shots from its copy of the same eyes.
    ///
    /// Eyes: a point on the head bone (Eye Offset), smoothed in the character's own space, so the animation's
    /// jitter doesn't come through and driving doesn't make it trail; then, on foot, stabilized like a chicken's head
    /// (CharacterSightline.Stabilize.cs), so the body's bounce doesn't reach the camera or the gun.
    /// Aim: on the owner it comes straight from CharacterAim (exact). On a remote copy it's the synced aim, smoothed so its
    /// network steps don't show.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterRoot))]
    public sealed partial class CharacterSightline : MonoBehaviour
    {
        [Header("Eyes")]
        [Tooltip("The head bone. Empty = the Animator's humanoid Head (from CharacterLocomotionAnimation).")]
        [SerializeField] private Transform head;
        [Tooltip("Where the eyes are, in the head bone's local space. Tune in Play Mode with Gizmos on " +
                 "(cyan sphere).")]
        [SerializeField] private Vector3 eyeOffset = new Vector3(0f, 0.08f, 0.1f);
        [Tooltip("Seconds to ease toward the head. Higher = steadier eyes, more lag. 0 = rigid.")]
        [Min(0f)] [SerializeField] private float smoothing = 0.1f;
        [Tooltip("Moved to the eyes every frame, so shots and reach start there. Empty = the EyePoint below this object.")]
        [SerializeField] private EyePoint eye;

        [Header("Remote Copies")]
        [Tooltip("How fast a remote copy's aim follows its synced aim (it arrives in network steps). 0 = instant.")]
        [Min(0f)] [SerializeField] private float aimSmoothSpeed = 15f;

        private CharacterRoot _player;
        private CharacterAim _aim;          // your own body only

        private Vector3 _smoothedLocal;  // smoothed eyes, in the character's own space
        private bool _hasSmoothed;

        private float _pitch, _yaw;      // remote copies: smoothed synced aim
        private int _aimFrame = -1;

        /// <summary>Has a head to put the eyes on (false = an error was logged at spawn).</summary>
        public bool IsReady { get; private set; }

        /// <summary>Where this body's eyes are this frame (world). Final after its LateTick (see CharacterRoot's frame order).</summary>
        public Vector3 EyePosition { get; private set; }

        /// <summary>Which way this body looks: the owner's aim (recoil and seat included), or a remote copy's smoothed synced aim.</summary>
        public Quaternion AimRotation
        {
            get
            {
                if (_aim != null) return _aim.AimRotation;
                UpdateRemoteAim();
                return Quaternion.Euler(_pitch, _yaw, 0f);
            }
        }

        /// <summary>Look pitch in degrees (down = positive), without recoil.</summary>
        public float AimPitch
        {
            get
            {
                if (_aim != null) return _aim.PitchDegrees;
                UpdateRemoteAim();
                return _pitch;
            }
        }

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake()
        {
            _player = GetComponent<CharacterRoot>();
            InitHeadAim();
        }

        /// <summary>The character spawned on the network. CharacterRoot calls this.</summary>
        internal void OnPlayerSpawned()
        {
            SpawnHeadAim();

            if (head == null && TryGetComponent(out CharacterLocomotionAnimation body)) head = body.HeadBone;
            if (head == null)
            {
                Debug.LogError($"[CharacterSightline] {name}: no head bone, so no eyes: the gun can't be held and " +
                               "your camera stays on the rig.", this);
                return;
            }

            // The machine that controls this character aims it directly (no network lag): you on yours, the
            // server for an NPC.
            if (_player.IsOwner)
            {
                _aim = _player.Aim;
                if (_aim == null)
                    Debug.LogError($"[CharacterSightline] {name}: no CharacterAim, so this body's aim is its synced aim (laggy).", this);
            }

            if (eye == null) eye = GetComponentInChildren<EyePoint>();
            if (eye == null)
                Debug.LogError($"[CharacterSightline] {name}: no EyePoint below the character, so shots and reach won't " +
                               "start from the eyes.", this);

            _pitch = _player.AimPitch;
            _yaw = _player.AimYaw;
            _aimFrame = Time.frameCount;
            IsReady = true;
        }

        /// <summary>The character is leaving the network. CharacterRoot calls this.</summary>
        internal void OnPlayerDespawned()
        {
            if (eye != null) eye.StopFollowing();
            IsReady = false;
        }

        /// <summary>
        /// Drop the eye smoothing: next frame the eyes are exactly on the head. For when the body jumps relative to
        /// the character's root (getting up from a ragdoll), which would otherwise slide the view across the gap.
        /// </summary>
        public void SnapEyes()
        {
            _hasSmoothed = false;
            _holding = false;   // stabilization starts over too
        }

        /// <summary>Per-frame presentation. CharacterRoot calls this, in its frame order.</summary>
        internal void LateTick()
        {
            if (!IsReady) return;

            // Eyes, in the character's own space (so driving doesn't make them trail), smoothed.
            Vector3 eyeLocal = transform.InverseTransformPoint(head.TransformPoint(eyeOffset));
            if (!_hasSmoothed || smoothing <= 0f)
            {
                _smoothedLocal = eyeLocal;
                _hasSmoothed = true;
            }
            else
            {
                _smoothedLocal = Vector3.Lerp(_smoothedLocal, eyeLocal, 1f - Mathf.Exp(-Time.deltaTime / smoothing));
            }
            EyePosition = Stabilized(transform.TransformPoint(_smoothedLocal), Time.deltaTime);
            if (eye != null) eye.Follow(EyePosition);
        }

        /// <summary>Once per frame: a remote copy's aim eases toward their synced aim.</summary>
        private void UpdateRemoteAim()
        {
            if (_aimFrame == Time.frameCount) return;
            _aimFrame = Time.frameCount;

            if (aimSmoothSpeed <= 0f)
            {
                _pitch = _player.AimPitch;
                _yaw = _player.AimYaw;
                return;
            }
            float t = 1f - Mathf.Exp(-aimSmoothSpeed * Time.deltaTime);
            _pitch = Mathf.Lerp(_pitch, _player.AimPitch, t);
            _yaw += Mathf.DeltaAngle(_yaw, _player.AimYaw) * t;   // DeltaAngle: 359° -> 1° the short way
        }

        private void OnDrawGizmosSelected()
        {
            if (head == null) return;
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(head.TransformPoint(eyeOffset), 0.03f);
        }
    }
}
