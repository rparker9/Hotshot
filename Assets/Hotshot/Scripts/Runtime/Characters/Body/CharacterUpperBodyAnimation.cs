using UnityEngine;
using UnityEngine.Serialization;
using Hotshot.Combat;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// EVERY BODY, presentation: the upper body's animation around the gun. Nothing here affects where shots go.
    ///  - The Animator's "Upper Body" layer plays hold / aim / reload clips for the shown weapon's hold type,
    ///    fading in and out with CharacterWeaponPose's Out (so it follows the gun coming out and going away).
    ///  - After animation, while armed: the chest is turned back to face the aim (undoing the torso twist of
    ///    the strafe clips) and follows part of the look pitch, so the shoulders stay square to the gun and
    ///    the hands can reach it. The head is put back afterwards, so head aim isn't doubled.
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

        [Header("Animator")]
        [SerializeField] private string upperBodyLayer = "Upper Body";
        [Tooltip("Int: 0 rifle, 1 pistol")]
        [SerializeField] private string weaponTypeParam = "WeaponType";
        [SerializeField] private string isAimingParam = "IsAiming";
        [SerializeField] private string isReloadingParam = "IsReloading";
        [Tooltip("Float 0..1: the reload states' Motion Time, so the clip fills exactly Reload Time")]
        [SerializeField] private string reloadProgressParam = "ReloadProgress";

        private CharacterShooting _shooting;
        private CharacterWeaponPose _pose;
        private CharacterSightline _sightline;
        private CharacterRoot _player;
        private Transform _leftUpperArm, _rightUpperArm;
        private bool _ready;

        private int _layer = -1;
        private int _weaponType, _isAiming, _isReloading, _reloadProgress;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake()
        {
            _shooting = GetComponent<CharacterShooting>();
            _pose = GetComponent<CharacterWeaponPose>();
            _sightline = GetComponent<CharacterSightline>();
            _player = GetComponent<CharacterRoot>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (animator != null && animator.isHuman)
            {
                _leftUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                _rightUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            }

            if (animator != null)
            {
                _layer = animator.GetLayerIndex(upperBodyLayer);
                if (_layer < 0)
                    Debug.LogError($"[CharacterUpperBodyAnimation] {name}: the Animator has no '{upperBodyLayer}' layer.", this);
                _weaponType = Param(weaponTypeParam);
                _isAiming = Param(isAimingParam);
                _isReloading = Param(isReloadingParam);
                _reloadProgress = Param(reloadProgressParam);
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
            if (_layer >= 0) animator.SetLayerWeight(_layer, 0f);
            _ready = true;
        }

        /// <summary>Per-frame presentation. CharacterRoot calls this, in its frame order.</summary>
        internal void LateTick()
        {
            if (!_ready) return;

            // Fade with the gun coming out / going away.
            float weight = _pose.Out;
            if (_layer >= 0) animator.SetLayerWeight(_layer, weight);

            WeaponDefinition def = _pose.Shown;
            if (def == null) return;

            // Animator: which clips (they apply on the next animation pass).
            if (_weaponType != 0) animator.SetInteger(_weaponType, (int)def.holdType);
            if (_isAiming != 0) animator.SetBool(_isAiming, _pose.IsAimingShown);
            if (_isReloading != 0) animator.SetBool(_isReloading, _shooting.IsReloadingShown);
            if (_reloadProgress != 0) animator.SetFloat(_reloadProgress, _shooting.ReloadProgress);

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

        /// <summary>Turn the chest back to face the aim (not while seated: the seat sets the body).</summary>
        private void SquareChest(float weight)
        {
            if (!squareChest || (_player != null && _player.IsSeated)) return;
            float yaw = Mathf.Clamp(ChestTwist, -maxChestYaw, maxChestYaw) * weight;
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

        // ============================================================
        // HELPERS
        // ============================================================

        /// <summary>Hash of a parameter the Animator has, or 0 (skipped, with a warning) if it doesn't.</summary>
        private int Param(string paramName)
        {
            if (animator.runtimeAnimatorController == null) return 0;
            foreach (var p in animator.parameters)
                if (p.name == paramName) return p.nameHash;

            Debug.LogWarning($"[CharacterUpperBodyAnimation] Animator has no '{paramName}' parameter; it will be skipped.", this);
            return 0;
        }
    }
}
