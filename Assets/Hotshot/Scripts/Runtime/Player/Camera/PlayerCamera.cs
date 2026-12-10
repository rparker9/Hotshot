using UnityEngine;
using Hotshot.Characters;

namespace Hotshot.Player
{
    /// <summary>
    /// YOUR PLAYER ONLY (ILocalPlayerOnly: CharacterRoot switches it on): places your camera, once per frame, after
    /// everything it depends on has moved. On every other copy of the player the camera object stays off.
    ///
    /// First person (on foot, or a first-person seat): it starts on the look rig (CharacterAim turns it) and then
    ///   1. moves to your body's eyes (CharacterSightline), so you see from your own head;
    ///   2. adds the head bob offset and tilt (PlayerCamera.Bob.cs);
    ///   3. while aiming, slides onto the gun's sight line and zooms (the weapon's ADS Sight Position x/y and
    ///      ADS FOV Multiplier; CharacterWeaponPose keeps the gun itself where everyone sees it);
    ///   4. hides your own head from this camera (PlayerCamera.Head.cs; TODO: stopgap, your shadow has no head).
    /// Third person (some vehicle seats): behind a focus point along your aim, pulled in if something's in the
    /// way. Switching between the two blends over View Blend Time. While driving, the speed effects
    /// (PlayerCamera.Speed.cs) add FOV, pull-back, drop, shake and banking on top.
    ///
    /// Shots and reach start from the same eyes (the EyePoint follows CharacterSightline); the aiming slide and head
    /// bob only move the camera. Owns the scene's fallback camera too (off while you have a player).
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterAim))]
    public sealed partial class PlayerCamera : MonoBehaviour, ILocalPlayerOnly, ICharacterView
    {
        [Tooltip("Your camera: a child of the look rig's Pitch Pivot")]
        [SerializeField] private Camera playerCamera;
        [Tooltip("Near clip plane, so your own hands and gun can come close without being cut off")]
        [Min(0.01f)] [SerializeField] private float nearClip = 0.05f;

        [Header("Third Person")]
        [SerializeField] private float thirdPersonCollisionRadius = 0.25f;
        [SerializeField] private LayerMask thirdPersonCollisionMask = ~0;
        [Tooltip("Seconds to blend between first and third person when getting in or out of a seat")]
        [SerializeField] private float viewBlendTime = 0.35f;

        private const string FallbackCameraTag = "FallbackCamera";

        private CharacterRoot _player;
        private CharacterAim _aim;
        private CharacterSightline _sightline;
        private CharacterWeaponPose _pose;
        private GameObject _fallbackCamera;
        private bool _ready;
        private float _baseFov;

        private Vector3 _firstPersonLocalPos;
        private Quaternion _firstPersonLocalRot;

        // First-person cosmetic offset (head bob, landing dip): PlayerCamera.Bob.cs. Position in the yaw pivot's space.
        private Vector3 _viewOffset;
        private Quaternion _viewTilt = Quaternion.identity;

        // Driving effects (PlayerCamera.Speed.cs): extra FOV, and a tilt applied to the third-person view
        private float _driveFov;
        private Quaternion _driveTilt = Quaternion.identity;

        // Third person: what the seat asked for this frame (SetThirdPerson, before LateTick)
        private bool _thirdPerson;
        private Vector3 _thirdPersonFocus;
        private float _thirdPersonDistance;
        private Rigidbody _thirdPersonIgnore;
        private Transform _thirdPersonIgnoreRoot;

        // View blend: from the camera pose at the moment of switching, toward the live target pose
        private float _blendProgress = 1f;   // 0 = just switched, 1 = done
        private Vector3 _blendFromPos;
        private Quaternion _blendFromRot;
        private readonly RaycastHit[] _hits = new RaycastHit[16];

        /// <summary>Your camera. On other players it exists but is switched off.</summary>
        public Camera Camera => playerCamera;

        // ---- ICharacterView (how shared character code reaches your camera) ----
        public Transform ViewTransform => _ready && playerCamera != null ? playerCamera.transform : null;
        void ICharacterView.LateTick() => LateTick();

        /// <summary>Third person, or still blending between views.</summary>
        public bool IsThirdPersonView => _thirdPerson || _blendProgress < 1f;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake()
        {
            _player = GetComponent<CharacterRoot>();
            _aim = GetComponent<CharacterAim>();
            _sightline = GetComponent<CharacterSightline>();
            _pose = GetComponent<CharacterWeaponPose>();
            InitSpeed();

            if (playerCamera == null)
            {
                Debug.LogError($"[PlayerCamera] {name}: no Player Camera assigned. You won't see anything.", this);
                return;
            }

            // Off on every copy until this is switched on (your own player only): one camera and one audio
            // listener per machine. Its pose on the rig is remembered before anything moves it.
            playerCamera.gameObject.SetActive(false);
            _firstPersonLocalPos = playerCamera.transform.localPosition;
            _firstPersonLocalRot = playerCamera.transform.localRotation;
            _baseFov = playerCamera.fieldOfView;
        }

        private void OnEnable()
        {
            if (playerCamera == null) return;   // Awake logged it

            if (playerCamera.transform.parent == null)
                Debug.LogError($"[PlayerCamera] {name}: the camera must be a child of the look rig's Pitch Pivot.", this);
            if (_sightline == null)
                Debug.LogError($"[PlayerCamera] {name}: no CharacterSightline, so the camera stays on the rig, not your eyes.", this);
            if (_pose == null)
                Debug.LogWarning($"[PlayerCamera] {name}: no CharacterWeaponPose, so aiming won't move or zoom the camera.", this);

            playerCamera.gameObject.SetActive(true);
            playerCamera.nearClipPlane = nearClip;

            _fallbackCamera = GameObject.FindGameObjectWithTag(FallbackCameraTag);
            if (_fallbackCamera != null) _fallbackCamera.SetActive(false);
            _ready = true;

            EnableBob();
            EnableSpeed();
        }

        private void OnDisable()
        {
            if (!_ready) return;
            ShowHead();
            DisableBob();
            DisableSpeed();
            // The camera object goes with the player; only the scene's fallback camera needs turning back on.
            if (_fallbackCamera == null) _fallbackCamera = GameObject.FindGameObjectWithTag(FallbackCameraTag);
            if (_fallbackCamera != null) _fallbackCamera.SetActive(true);
            _ready = false;
        }

        // ============================================================
        // API
        // ============================================================

        /// <summary>
        /// Third person: the camera goes behind the focus point along your aim, pulled in if something is in
        /// the way. Call every frame (before LateTick) while it should be active (CharacterRiding does, for third-person
        /// seats). The speed effects are added on top while driving.
        /// cut: switch instantly instead of blending (the blend starts from a fixed spot, which looks wrong when the
        /// focus is flying away, e.g. a knockdown). ignoreRoot: colliders under it don't pull the camera in either
        /// (e.g. the ragdoll's physics skeleton, which isn't under the player).
        /// </summary>
        public void SetThirdPerson(Vector3 focus, float distance, Rigidbody ignore = null, bool cut = false,
                                   Transform ignoreRoot = null)
        {
            if (!_ready) return;

            if (!_thirdPerson)
            {
                if (cut) _blendProgress = 1f;
                else BeginViewBlend();
                _thirdPerson = true;
            }

            // Just store it: LateTick places the camera (and blends into it after a switch).
            _thirdPersonFocus = focus;
            _thirdPersonDistance = distance;
            _thirdPersonIgnore = ignore;
            _thirdPersonIgnoreRoot = ignoreRoot;
        }

        /// <summary>Third person: behind the focus along the aim, pulled in if something's in the way.</summary>
        private void ThirdPersonPose(out Vector3 position, out Quaternion rotation)
        {
            Vector3 focus = _thirdPersonFocus + _speedFocusOffset;
            float distance = _thirdPersonDistance + _speedExtraDistance;

            Vector3 dir = _aim.AimDirection;
            float dist = distance;
            int count = Physics.SphereCastNonAlloc(focus, thirdPersonCollisionRadius, -dir, _hits, distance,
                                                   thirdPersonCollisionMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var h = _hits[i];
                if (h.distance <= 0f) continue;                                          // overlapping at start (inside the vehicle)
                if (_thirdPersonIgnore != null && h.rigidbody == _thirdPersonIgnore) continue;   // not our own vehicle
                if (h.collider.transform.IsChildOf(transform)) continue;                  // or ourselves
                if (_thirdPersonIgnoreRoot != null && h.collider.transform.IsChildOf(_thirdPersonIgnoreRoot)) continue;
                if (h.distance < dist) dist = h.distance;
            }
            dist = Mathf.Max(0.5f, dist - 0.1f);

            position = focus - dir * dist;
            rotation = Quaternion.LookRotation(dir, Vector3.up) * _driveTilt;
        }

        /// <summary>Back to first person: blends, or switches instantly with cut.</summary>
        public void ClearThirdPerson(bool cut = false)
        {
            if (!_thirdPerson || !_ready) return;
            if (cut) _blendProgress = 1f;
            else BeginViewBlend();
            _thirdPerson = false;
        }

        /// <summary>Turn the camera off and on (UI, cutscenes...).</summary>
        public void SetCameraEnabled(bool on)
        {
            if (_ready) playerCamera.enabled = on;
        }

        // ============================================================
        // PLACEMENT (every frame)
        // ============================================================

        /// <summary>Per-frame presentation. CharacterRoot calls this, in its frame order.</summary>
        internal void LateTick()
        {
            if (!_ready) return;
            float dt = Time.deltaTime;
            UpdateSpeed(dt);
            UpdateBob(dt);

            Transform cam = playerCamera.transform;
            float ads = AimAmount(out Vector2 sightSlide);

            // Where the camera should be this frame.
            Vector3 targetPos;
            Quaternion targetRot;
            if (_thirdPerson)
            {
                ThirdPersonPose(out targetPos, out targetRot);
                ads = 0f;
            }
            else
            {
                FirstPersonPose(cam, sightSlide * ads, out targetPos, out targetRot);
            }

            if (_blendProgress < 1f)
            {
                _blendProgress = viewBlendTime > 0f ? Mathf.Min(1f, _blendProgress + dt / viewBlendTime) : 1f;
                float t = Mathf.SmoothStep(0f, 1f, _blendProgress);   // ease in and out
                targetPos = Vector3.Lerp(_blendFromPos, targetPos, t);
                targetRot = Quaternion.Slerp(_blendFromRot, targetRot, t);
            }

            cam.SetPositionAndRotation(targetPos, targetRot);
            float fov = (_baseFov + _driveFov) * Mathf.Lerp(1f, CurrentAdsFov(), ads);
            playerCamera.fieldOfView = Mathf.Clamp(fov, 1f, 170f);

            HideHead();   // TODO(head): stopgap, your shadow has no head (PlayerCamera.Head.cs)
        }

        /// <summary>First person: rig pose, moved to the eyes, plus the head bob offset and the sight-line slide.</summary>
        private void FirstPersonPose(Transform cam, Vector2 slide, out Vector3 position, out Quaternion rotation)
        {
            Transform pivot = cam.parent;   // the Pitch Pivot

            // The head bob offset is in the yaw pivot's space; turn it into the pitch pivot's.
            Vector3 offset = Quaternion.Inverse(pivot.localRotation) * _viewOffset;
            Vector3 rigEye = pivot.TransformPoint(_firstPersonLocalPos);
            position = pivot.TransformPoint(_firstPersonLocalPos + offset);
            rotation = pivot.rotation * _firstPersonLocalRot * _viewTilt;

            if (_sightline != null && _sightline.IsReady)
                position += _sightline.EyePosition - rigEye;

            position += rotation * new Vector3(slide.x, slide.y, 0f);
        }

        /// <summary>How far into aiming the gun is (0..1), and where its sight line sits from the eye (x, y).</summary>
        private float AimAmount(out Vector2 sightSlide)
        {
            sightSlide = Vector2.zero;
            if (_pose == null || _pose.Shown == null) return 0f;
            sightSlide = new Vector2(_pose.Shown.adsSightPosition.x, _pose.Shown.adsSightPosition.y);
            return _pose.Ads;
        }

        private float CurrentAdsFov() =>
            _pose != null && _pose.Shown != null ? _pose.Shown.adsFovMultiplier : 1f;

        /// <summary>Start blending from wherever the camera is right now.</summary>
        private void BeginViewBlend()
        {
            _blendFromPos = playerCamera.transform.position;
            _blendFromRot = playerCamera.transform.rotation;
            _blendProgress = 0f;
        }
    }
}
