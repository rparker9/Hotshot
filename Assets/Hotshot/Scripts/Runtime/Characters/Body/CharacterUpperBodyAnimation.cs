using UnityEngine;
using UnityEngine.Serialization;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// EVERY BODY, presentation: the upper body around the gun, all procedural (no clips, so any gun of any
    /// size or shape works the same). Nothing here affects where shots go.
    ///  - After the locomotion animation, while the gun is out (weighted by CharacterWeaponPose's Out, so it
    ///    follows the gun coming out and going away): the chest is turned back to face the aim (undoing the
    ///    torso twist of the strafe clips) and follows part of the look pitch, so the shoulders stay square to
    ///    the gun and the hands can reach it. The head is put back afterwards, so head aim isn't doubled.
    /// CharacterWeaponPose then places the gun and puts the hands on it.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterShooting), typeof(CharacterWeaponPose), typeof(CharacterSightline))]
    public sealed class CharacterUpperBodyAnimation : MonoBehaviour
    {
        [Header("Body")]
        [SerializeField] private Animator animator;
        [Tooltip("Spine bones that bend with the look pitch, hips to chest (e.g. Spine, Spine1, Spine2)")]
        [SerializeField] private Transform[] spineBones;
        [SerializeField] private Transform head;

        [Header("Chest")]
        [Tooltip("How much of the look pitch the chest follows while armed, so the shoulders stay near the gun.")]
        [FormerlySerializedAs("ownerSpinePitch")]
        [Range(0f, 1f)] [SerializeField] private float spinePitch = 0.5f;
        [Tooltip("Most the chest bends either way, so extreme looks never fold the body")]
        [Unit("°")] [SerializeField, Range(0f, 90f)] private float maxChestPitch = 40f;
        [Tooltip("While armed, turn the chest to face the aim, undoing any twist from the locomotion clips " +
                 "(strafing), so both shoulders stay in reach of the gun.")]
        [SerializeField] private bool squareChest = true;
        [Tooltip("Most the chest is turned to square it, so a sharp twist never wrings the spine")]
        [Unit("°")] [SerializeField, Range(0f, 90f)] private float maxChestYaw = 60f;

        [Tooltip("While armed, how far the chest turns past square, left shoulder forward (a shooter's bladed stance), " +
         "so the left hand reaches the underside of the gun. 0 = square to the aim.")]
        [Unit("°")][SerializeField, Range(0f, 60f)] private float bladeAngle = 25f;

        private CharacterWeaponPose _pose;
        private CharacterSightline _sightline;
        private CharacterRoot _player;
        private Transform _leftUpperArm, _rightUpperArm;
        private bool _ready;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake()
        {
            _pose = GetComponent<CharacterWeaponPose>();
            _sightline = GetComponent<CharacterSightline>();
            _player = GetComponent<CharacterRoot>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (animator != null && animator.isHuman)
            {
                _leftUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                _rightUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            }
        }

        /// <summary>The character spawned on the network. CharacterRoot calls this.</summary>
        internal void OnPlayerSpawned()
        {
            if (animator == null)
            {
                Debug.LogError($"[CharacterUpperBodyAnimation] {name}: needs an Animator. No upper-body animation.", this);
                return;
            }
            _ready = true;
        }

        /// <summary>Per-frame presentation. CharacterRoot calls this, in its frame order.</summary>
        internal void LateTick()
        {
            if (!_ready) return;

            // Fade with the gun coming out / going away.
            float weight = _pose.Out;
            if (_pose.Shown == null) return;

            if (spineBones == null || spineBones.Length == 0 || weight <= 0f || !_sightline.IsReady) return;
            Quaternion headBefore = head != null ? head.rotation : Quaternion.identity;
            SquareChest(weight);
            PitchChest(weight);
            if (head != null) head.rotation = headBefore;
        }

        /// <summary>
        /// How far the chest is turned away from the aim, degrees, around world up (+ = needs turning left).
        /// Measured across the shoulders, so it doesn't depend on how the rig's bones are oriented.
        /// </summary>
        public float ChestTwist
        {
            get
            {
                if (_leftUpperArm == null || _rightUpperArm == null || !_sightline.IsReady) return 0f;
                Vector3 across = Vector3.ProjectOnPlane(_leftUpperArm.position - _rightUpperArm.position, Vector3.up);
                Vector3 aimForward = Vector3.ProjectOnPlane(_sightline.AimRotation * Vector3.forward, Vector3.up);
                Vector3 aimLeft = Vector3.Cross(aimForward, Vector3.up);
                if (across.sqrMagnitude < 1e-6f || aimLeft.sqrMagnitude < 1e-6f) return 0f;
                return Vector3.SignedAngle(across, aimLeft, Vector3.up);
            }
        }

        /// <summary>Turn the chest to face the aim, bladed by Blade Angle (not while seated: the seat sets the body).</summary>
        private void SquareChest(float weight)
        {
            if (!squareChest || (_player != null && _player.IsSeated)) return;
            float yaw = Mathf.Clamp(ChestTwist + bladeAngle, -maxChestYaw, maxChestYaw) * weight;
            TurnSpine(Quaternion.AngleAxis(yaw, Vector3.up));
        }

        // ============================================================
        // CHEST
        // ============================================================

        /// <summary>The chest follows part of the look pitch (while the gun is out). The head stays where head aim put it.</summary>
        private void PitchChest(float weight)
        {
            float pitch = Mathf.Clamp(_sightline.AimPitch * spinePitch, -maxChestPitch, maxChestPitch) * weight;
            TurnSpine(Quaternion.AngleAxis(pitch, animator.transform.right));
        }

        /// <summary>
        /// Spread a world-space turn evenly over the spine. Each bone turns by a share, and each share
        /// also carries the bones above it, so the chest ends up turned by the whole amount.
        /// </summary>
        private void TurnSpine(Quaternion turn)
        {
            Quaternion step = Quaternion.Slerp(Quaternion.identity, turn, 1f / spineBones.Length);
            foreach (Transform bone in spineBones)
                if (bone != null) bone.rotation = step * bone.rotation;
        }
    }
}
