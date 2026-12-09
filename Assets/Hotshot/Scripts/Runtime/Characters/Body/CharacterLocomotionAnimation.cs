using System;
using UnityEngine;
using Hotshot.Vehicles;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// Presentation only: drives the character Animator and body rotation from CharacterRoot.
    ///
    /// - Every character, on every machine: full locomotion, every frame.
    /// - The local player: the same body, seen from inside (true first person). Renderers in Shadows Only For
    ///   Owner (e.g. the head) only cast shadows for you. It always animates, even off camera: its walk cycle is
    ///   the stride clock for your head bob and footsteps, and the camera follows its head.
    ///
    /// Stride clock: the Locomotion state's normalized time. FootDown fires as each foot touches down;
    /// StrideCycle says where in the two-step cycle the body is.
    /// Gait: the one smoothed gait (0 still, 1 walk, 2 run, 3 sprint) that the head bob and footsteps read.
    ///
    /// Everything is read from synced state every frame, so late joiners are correct immediately.
    /// Missing optional Animator parameters are skipped quietly.
    /// </summary>
    [RequireComponent(typeof(CharacterRoot), typeof(CharacterMovement))]
    public sealed class CharacterLocomotionAnimation : MonoBehaviour
    {
        [Header("Character Model")]
        [Tooltip("Character visual root: rotates to face the aim direction (or the seat)")]
        [SerializeField] private Transform characterModelRoot;

        [Tooltip("For your own player these only cast shadows (the camera sits inside them), e.g. the head once " +
                 "it's a separate mesh. Everyone else sees them normally.")]
        [SerializeField] private Renderer[] shadowsOnlyForOwner = new Renderer[0];

        [Header("Animator Parameters")]
        [SerializeField] private string moveSpeedParam = "MoveSpeed";
        [SerializeField] private string moveXParam = "MoveX";
        [SerializeField] private string moveYParam = "MoveY";
        [SerializeField] private string isGroundedParam = "IsGrounded";
        [SerializeField] private string isJumpingParam = "IsJumping";
        [SerializeField] private string isCrouchingParam = "IsCrouching";
        [SerializeField] private string isSprintingParam = "IsSprinting";
        [Tooltip("Int: 0 = hands free, 1 = carrying")]
        [SerializeField] private string holdPoseParam = "HoldPose";
        [Tooltip("Bool: true while in a vehicle seat")]
        [SerializeField] private string isSeatedParam = "IsSeated";

        [Tooltip("Float: clip playback rate, so feet match the ground (use as the Locomotion state's Speed Multiplier)")]
        [SerializeField] private string locomotionSpeedParam = "LocomotionSpeed";

        [Header("Locomotion (walk, run and sprint speeds come from CharacterMovement's MovementSettings)")]
        [Tooltip("The forward walk clip WITH root motion (Walk01_Forward [RM]). Only its travel speed is read, so " +
                 "playback can match ground speed; the blend tree keeps using the in-place clips.")]
        [SerializeField] private AnimationClip walkClip;
        [Tooltip("Run01_Forward [RM], read the same way")]
        [SerializeField] private AnimationClip runClip;
        [Tooltip("Sprint01_Forward [RM], read the same way")]
        [SerializeField] private AnimationClip sprintClip;
        [Tooltip("Limits on the playback rate. Hitting a limit means your movement speed and the clip are far apart.")]
        [SerializeField] private Vector2 playbackRateRange = new(0.6f, 1.6f);

        [Header("Steps")]
        [Tooltip("The walk/run/sprint state on the base layer. Its normalized time is the stride clock.")]
        [SerializeField] private string locomotionState = "Locomotion";
        [Tooltip("Where the first foot touches down in the locomotion clips, as a fraction of the cycle (0-0.5). " +
                 "The other foot lands half a cycle later. Scrub Walk01_Forward's preview to find it.")]
        [SerializeField, Range(0f, 0.5f)] private float footContact = 0f;

        [Header("Tuning")]
        [Tooltip("Smooth gait changes (seconds, 0 = instant)")]
        [SerializeField] private float speedSmoothTime = 0.1f;
        [Tooltip("Smooth the blend position (seconds, 0 = instant)")]
        [SerializeField] private float inputDampTime = 0.1f;
        [Tooltip("Body turn speed (degrees/second, 0 = instant)")]
        [SerializeField] private float bodyRotationSpeed = 720f;

        private const float Epsilon = 0.001f;
        /// <summary>Below this gait the blend tree is mostly idle: no steps.</summary>
        private const float MinStepGait = 0.1f;

        // ---- Stride clock (every machine) ----

        /// <summary>A foot touched down in the walk/run/sprint cycle.</summary>
        public event Action FootDown;

        /// <summary>Walking or running on the ground in the locomotion state, so StrideCycle means something.</summary>
        public bool IsStepping { get; private set; }

        /// <summary>0..1 over one full stride (two steps). 0 and 0.5 are the feet touching down.</summary>
        public float StrideCycle { get; private set; }

        /// <summary>0 still, 1 walk, 2 run, 3 sprint, smoothed. The one gait every presentation system reads.</summary>
        public float Gait => _gait;

        /// <summary>The body's root (turns to face the aim), and its head and neck bones: for the head bob.</summary>
        public Transform ModelRoot => characterModelRoot;
        public Transform HeadBone { get; private set; }
        public Transform NeckBone { get; private set; }

        private Animator _animator;
        private CharacterRoot _player;
        private CharacterRiding _riding;
        private MovementSettings _movement;
        private float _walkClipSpeed, _runClipSpeed, _sprintClipSpeed;   // m/s, read from the [RM] clips

        // Parameter hashes (0 = the Animator doesn't have it; skipped)
        private int _moveSpeed, _moveX, _moveY;
        private int _isGrounded, _isJumping, _isCrouching, _isSprinting;
        private int _holdPose, _isSeated;
        private int _locomotionSpeed;

        private int _locomotionHash;
        private float _lastStrideTime = float.NaN;   // last frame's stride time (cycles since the first foot down)

        private float _gait;            // 0 idle, 1 walk, 2 run, 3 sprint (smoothed)
        private float _gaitVelocity;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake()
        {
            var _animators = GetComponentsInChildren<Animator>();
            _player = GetComponent<CharacterRoot>();
            _riding = GetComponent<CharacterRiding>();

            if (_animators == null || _animators.Length == 0)
            {
                Debug.LogError($"[CharacterLocomotionAnimation] No Animator under {name}.", this);
                return;
            }

            // Ensure the animator chosen has the 'Player' tag
            _animator = null;
            if (_animators.Length == 1) _animator = _animators[0];
            else
            {
                foreach (var a in _animators)
                    if (a.CompareTag("Player"))
                    {
                        _animator = a;
                        break;
                    }
            }
            
            if (_animator == null)
            {
                Debug.LogError($"[CharacterLocomotionAnimation] No Animator with the 'Player' tag under {name}.", this);
                return;
            }

            // Locomotion is required; the rest is optional.
            _moveSpeed = Param(moveSpeedParam);
            _moveX = Param(moveXParam, required: true);
            _moveY = Param(moveYParam, required: true);
            _isGrounded = Param(isGroundedParam);
            _isJumping = Param(isJumpingParam);
            _isCrouching = Param(isCrouchingParam);
            _isSprinting = Param(isSprintingParam);
            _holdPose = Param(holdPoseParam);
            _isSeated = Param(isSeatedParam);
            _locomotionSpeed = Param(locomotionSpeedParam);

            _locomotionHash = Animator.StringToHash(locomotionState);
            if (!_animator.HasState(0, _locomotionHash))
                Debug.LogError($"[CharacterLocomotionAnimation] No '{locomotionState}' state on the Animator's base layer: no footsteps or head bob.", this);

            _movement = GetComponent<CharacterMovement>().Settings;
            if (_movement == null)
                Debug.LogError($"[CharacterLocomotionAnimation] CharacterMovement on {name} has no MovementSettings: no locomotion.", this);

            _walkClipSpeed = ClipSpeed(walkClip, "Walk Clip");
            _runClipSpeed = ClipSpeed(runClip, "Run Clip");
            _sprintClipSpeed = ClipSpeed(sprintClip, "Sprint Clip");

            if (_animator.isHuman)
            {
                HeadBone = _animator.GetBoneTransform(HumanBodyBones.Head);
                NeckBone = _animator.GetBoneTransform(HumanBodyBones.Neck);
            }
            if (HeadBone == null || NeckBone == null)
                Debug.LogError($"[CharacterLocomotionAnimation] {name}: the body has no humanoid Head and Neck bones.", this);
        }

        /// <summary>The character spawned on the network. CharacterRoot calls this.</summary>
        internal void OnPlayerSpawned()
        {
            if (_player.IsLocal)
            {
                foreach (Renderer r in shadowsOnlyForOwner)
                    if (r != null) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
                // Off camera (looking up) it must still animate: it's the stride clock, and the camera follows its head.
                _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }

            // Start from the current state with no smoothing (correct for late joiners).
            Animate(instant: true);
        }

        /// <summary>Per-frame presentation. CharacterRoot calls this, in its frame order.</summary>
        internal void LateTick()
        {
            if (!_player.IsSpawned || _animator == null) return;

            Animate(instant: false);
            UpdateStrideClock();
        }

        // ============================================================
        // MODES
        // ============================================================

        /// <summary>Full locomotion from synced state (every character, every machine).</summary>
        private void Animate(bool instant)
        {
            SetLocomotion(instant);

            SetBool(_isGrounded, _player.IsGrounded);
            SetBool(_isJumping, _player.IsJumping);
            SetBool(_isCrouching, _player.IsCrouching);
            SetBool(_isSprinting, _player.IsSprinting);

            ApplyPoses();
            ApplyBodyRotation(instant);
        }

        /// <summary>
        /// Reads the Locomotion state's normalized time (it counts up by 1 per cycle while the clips loop) and
        /// raises FootDown each time it passes a foot contact: Foot Contact, then half a cycle later.
        /// Only while actually moving on the ground; otherwise not stepping.
        /// </summary>
        private void UpdateStrideClock()
        {
            AnimatorStateInfo info = _animator.GetCurrentAnimatorStateInfo(0);
            bool stepping = info.shortNameHash == _locomotionHash && _gait >= MinStepGait
                            && _player.IsGrounded && !_player.IsSeated;

            if (!stepping)
            {
                IsStepping = false;
                _lastStrideTime = float.NaN;
                return;
            }

            float t = info.normalizedTime - footContact;   // whole numbers = first foot down, halves = second
            StrideCycle = t - Mathf.Floor(t);
            IsStepping = true;

            // Passed a half-cycle mark since last frame (and the state didn't restart) = a foot came down.
            if (!float.IsNaN(_lastStrideTime) && t > _lastStrideTime
                && Mathf.Floor(t * 2f) > Mathf.Floor(_lastStrideTime * 2f))
                FootDown?.Invoke();

            _lastStrideTime = t;
        }

        // ============================================================
        // PIECES
        // ============================================================

        /// <summary>
        /// The locomotion blend tree is rings around idle: walk at radius 1, run at 2, sprint at 3 (front only).
        /// MoveX/MoveY = movement direction relative to the BODY, scaled by gait (0 idle, 1 walk, 2 run, 3 sprint).
        /// MoveSpeed = gait alone (for transitions). LocomotionSpeed = playback rate so feet don't slide.
        /// </summary>
        private void SetLocomotion(bool instant)
        {
            float speed = _player.Speed;
            float target = GaitFromSpeed(speed);

            if (instant || speedSmoothTime <= 0f)
            {
                _gait = target;
                _gaitVelocity = 0f;
            }
            else
            {
                _gait = Mathf.SmoothDamp(_gait, target, ref _gaitVelocity, speedSmoothTime);
            }

            // Snap tiny values to 0 so the blend tree truly idles.
            if (_gait < Epsilon)
            {
                _gait = 0f;
                _gaitVelocity = 0f;
            }

            Vector2 blend = BodyRelativeDirection() * _gait;

            if (instant || inputDampTime <= 0f)
            {
                _animator.SetFloat(_moveX, blend.x);
                _animator.SetFloat(_moveY, blend.y);
            }
            else
            {
                _animator.SetFloat(_moveX, blend.x, inputDampTime, Time.deltaTime);
                _animator.SetFloat(_moveY, blend.y, inputDampTime, Time.deltaTime);
            }

            if (_moveSpeed != 0) _animator.SetFloat(_moveSpeed, _gait);
            if (_locomotionSpeed != 0) _animator.SetFloat(_locomotionSpeed, PlaybackRate(speed, _gait));
        }

        /// <summary>
        /// Move input is relative to the aim yaw, but the body turns toward the aim over a few frames.
        /// Re-express it relative to where the body actually faces, so strafes stay correct while turning.
        /// </summary>
        private Vector2 BodyRelativeDirection()
        {
            Vector2 input = _player.MoveInput;
            if (input.sqrMagnitude < Epsilon * Epsilon) return Vector2.zero;
            if (characterModelRoot == null) return input.normalized;

            Vector3 world = Quaternion.Euler(0f, _player.AimYaw, 0f) * new Vector3(input.x, 0f, input.y);
            Vector3 local = Quaternion.Inverse(characterModelRoot.rotation) * world;
            return new Vector2(local.x, local.z).normalized;
        }

        /// <summary>0 at rest, 1 walk, 2 run, 3 sprint (see MovementSettings.Gait).</summary>
        private float GaitFromSpeed(float speed) => _movement != null ? _movement.Gait(speed) : 0f;

        /// <summary>
        /// Actual speed / the speed the blended clips travel at, so feet match the ground.
        /// Below gait 1 the tree blends walk with idle, so the clips' speed scales down with gait.
        /// </summary>
        private float PlaybackRate(float speed, float gait)
        {
            if (gait < 0.1f) return 1f;

            float clipSpeed;
            if (gait <= 1f) clipSpeed = _walkClipSpeed * gait;
            else if (gait <= 2f) clipSpeed = Mathf.Lerp(_walkClipSpeed, _runClipSpeed, gait - 1f);
            else clipSpeed = Mathf.Lerp(_runClipSpeed, _sprintClipSpeed, gait - 2f);

            if (clipSpeed < 0.01f) return 1f;
            return Mathf.Clamp(speed / clipSpeed, playbackRateRange.x, playbackRateRange.y);
        }

        /// <summary>
        /// How fast a root-motion clip travels across the ground (m/s): Unity's average root velocity, flattened.
        /// Should match the Average Velocity the clip's import Inspector shows.
        /// </summary>
        private float ClipSpeed(AnimationClip clip, string field)
        {
            if (clip == null)
            {
                Debug.LogError($"[CharacterLocomotionAnimation] {name}: no {field}, so feet will slide at that gait.", this);
                return 0f;
            }

            Vector3 v = clip.averageSpeed;
            float speed = new Vector2(v.x, v.z).magnitude;
            if (speed < 0.01f)
                Debug.LogError($"[CharacterLocomotionAnimation] {name}: {field} '{clip.name}' doesn't travel. Use the [RM] (root motion) version.", this);
            return speed;
        }

        /// <summary>
        /// Upper-body pose (carrying) and sitting.
        /// </summary>
        private void ApplyPoses()
        {
            bool holding = _player.IsHolding;
            bool seated = _riding != null && _riding.IsSeated;

            if (_holdPose != 0) _animator.SetInteger(_holdPose, holding ? 1 : 0);
            SetBool(_isSeated, seated);
        }

        /// <summary>
        /// Face the seat when seated (no lag), otherwise turn toward the aim direction.
        /// </summary>
        private void ApplyBodyRotation(bool instant)
        {
            if (characterModelRoot == null) return;

            VehicleSeat seat = _riding != null ? _riding.CurrentSeat : null;
            Quaternion target = seat != null ? seat.transform.rotation : _player.BodyRotation;

            if (seat != null || instant || bodyRotationSpeed <= 0f)
                characterModelRoot.rotation = target;
            else
                characterModelRoot.rotation = Quaternion.RotateTowards(
                    characterModelRoot.rotation, target, bodyRotationSpeed * Time.deltaTime);
        }

        // ============================================================
        // HELPERS
        // ============================================================

        private void SetBool(int hash, bool value)
        {
            if (hash != 0) _animator.SetBool(hash, value);
        }

        /// <summary>Hash of a parameter the Animator has, or 0 (skipped) if it doesn't.</summary>
        private int Param(string paramName, bool required = false)
        {
            foreach (var p in _animator.parameters)
                if (p.name == paramName) return p.nameHash;

            if (required) Debug.LogError($"[CharacterLocomotionAnimation] Animator is missing required parameter '{paramName}'.", this);
            else Debug.LogWarning($"[CharacterLocomotionAnimation] Animator has no '{paramName}' parameter; it will be skipped.", this);
            return 0;
        }
    }
}