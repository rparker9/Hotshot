using UnityEngine;

namespace Hotshot.Characters
{
    /// <summary>
    /// THE CONTROLLING MACHINE ONLY (IOwnerOnly: CharacterRoot switches it on for the owner): the character's aim.
    /// Yours on your machine; an NPC's on the server. It turns the look rig (Yaw Pivot, then Pitch Pivot), with
    /// pitch limits: by mouse look (ApplyLook, with sensitivity and smoothing; the player's brain) or outright
    /// (SetAngles; an AI aiming at something). Recoil kicks it and settles back; in a vehicle seat it's relative
    /// to the seat, with a yaw limit.
    /// It never moves the camera itself (PlayerCamera does). Other machines see your aim through CharacterRoot.
    ///
    /// SetEyeHeight raises or lowers the rig for seats, and works on every machine (switched off or not). (Shots and reach start from the EyePoint,
    /// which CharacterSightline keeps on the body's eyes; the rig height is what the camera starts from.)
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CharacterAim : MonoBehaviour, IOwnerOnly
    {
        [Header("Look Rig")]
        [Tooltip("Turns left/right (world space, or relative to the seat)")]
        [SerializeField] private Transform yawPivot;
        [Tooltip("Turns up/down (child of Yaw Pivot)")]
        [SerializeField] private Transform pitchPivot;

        [Header("Sensitivity")]
        [SerializeField] private float lookSensitivityX = 0.10f;
        [SerializeField] private float lookSensitivityY = 0.10f;

        [Header("Pitch Limits")]
        [SerializeField] private float pitchMin = -80f;
        [SerializeField] private float pitchMax = 80f;

        [Header("Smoothing")]
        [Tooltip("Higher = smoother look. 0 = instant. Try 15-25.")]
        [SerializeField] private float lookSmoothing = 20f;
        [Tooltip("Seated: seconds to ease the seat's rotation into your aim. Filters out the vehicle's very fast " +
                 "physics jitter while keeping slower bumps and turns. 0 = follow the seat exactly.")]
        [SerializeField, Min(0f)] private float seatViewSmoothing = 0.03f;

        [Header("Recoil")]
        [Tooltip("How fast the aim moves into a kick. Higher = punchier. How fast it settles back is the weapon's " +
                 "Recoil Return Speed.")]
        [SerializeField] private float recoilSnappiness = 25f;

        private float _yaw;
        private float _pitch;
        private Vector2 _smoothedLookDelta;

        // Eye height: the rig's height above the character's root (captured on first use)
        private float _standingEyeHeight;
        private bool _eyeHeightCaptured;

        // Vehicle seat: aim is relative to this rotation (eased, see seatViewSmoothing), with a yaw limit
        private Quaternion? _reference;
        private float _yawLimit = 180f;

        // Recoil goes into _pitch/_yaw themselves (one angle, one clamp), eased in over a few frames.
        // x = pitch, y = yaw (degrees). Pending: kick still to come. Owed: kick that came, still to settle back
        // (less whatever you've pulled back yourself).
        private Vector2 _kickPending;
        private Vector2 _kickOwed;
        private float _recoilReturnSpeed;   // the last kick's (its weapon's Recoil Return Speed); 0 = the kick stays

        // ============================================================
        // READ
        // ============================================================

        /// <summary>Look pitch in degrees, recoil included (down = positive).</summary>
        public float PitchDegrees => _pitch;

        /// <summary>World-space heading of the aim (differs from the look yaw while seated).</summary>
        public float WorldYaw => yawPivot != null ? yawPivot.eulerAngles.y : _yaw;

        /// <summary>Where you're aiming, recoil and seat included: the Pitch Pivot's rotation.</summary>
        public Quaternion AimRotation => pitchPivot != null ? pitchPivot.rotation
                                       : yawPivot != null ? yawPivot.rotation : transform.rotation;

        /// <summary>Forward along the aim (for raycasts, the third-person camera...).</summary>
        public Vector3 AimDirection => AimRotation * Vector3.forward;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake()
        {
            if (yawPivot == null || pitchPivot == null)
                Debug.LogError($"[CharacterAim] {name}: needs Yaw Pivot and Pitch Pivot. No aiming.", this);
        }

        private void OnEnable()
        {
            if (yawPivot != null) _yaw = yawPivot.eulerAngles.y;
            if (pitchPivot != null) _pitch = Mathf.DeltaAngle(0f, pitchPivot.localEulerAngles.x);   // -180..180
        }

        /// <summary>Per-frame presentation. CharacterRoot calls this, in its frame order.</summary>
        internal void LateTick() => UpdateRecoil(Time.deltaTime);

        // ============================================================
        // INPUT (from CharacterControl)
        // ============================================================

        /// <summary>Apply this frame's raw look input (e.g. mouse delta).</summary>
        public void ApplyLook(Vector2 lookDelta, float deltaTime)
        {
            lookDelta = new Vector2(lookDelta.x * lookSensitivityX, lookDelta.y * lookSensitivityY);

            if (lookSmoothing > 0f)
                _smoothedLookDelta = Vector2.Lerp(_smoothedLookDelta, lookDelta, 1f - Mathf.Exp(-lookSmoothing * deltaTime));
            else
                _smoothedLookDelta = lookDelta;

            float yawBefore = _yaw, pitchBefore = _pitch;
            _yaw += _smoothedLookDelta.x;
            if (_yaw >= 360f || _yaw <= -360f) _yaw = Mathf.Repeat(_yaw, 360f);

            _pitch -= _smoothedLookDelta.y;   // mouse up = look up
            _pitch = Mathf.Clamp(_pitch, pitchMin, pitchMax);

            // Pulling against a kick is settling back yourself: that much is no longer owed.
            _kickOwed.x = PayBack(_kickOwed.x, _pitch - pitchBefore);
            _kickOwed.y = PayBack(_kickOwed.y, Mathf.DeltaAngle(yawBefore, _yaw));

            UpdateTransforms();
        }

        // ============================================================
        // CHANGES FROM OTHER SYSTEMS
        // ============================================================

        /// <summary>Turn the aim by a yaw amount (e.g. when the ground you stand on turns).</summary>
        public void AddYaw(float degrees)
        {
            _yaw = Mathf.Repeat(_yaw + degrees, 360f);
            UpdateTransforms();
        }

        /// <summary>Set the aim outright (getting out of a vehicle, respawn...).</summary>
        public void SetAngles(float yaw, float pitch)
        {
            _yaw = yaw;
            _pitch = Mathf.Clamp(pitch, pitchMin, pitchMax);
            _smoothedLookDelta = Vector2.zero;
            _kickPending = _kickOwed = Vector2.zero;   // a fresh aim: no kick left to come or settle
            UpdateTransforms();
        }

        /// <summary>
        /// Make the aim relative to a rotation (a vehicle seat), or pass null to return to world space.
        /// Entering faces the seat's forward; leaving keeps the current world heading.
        /// Expects one call per frame while seated (CharacterRiding calls it every LateTick).
        /// </summary>
        public void SetReference(Quaternion? reference, float yawLimit = 180f)
        {
            if (reference.HasValue && !_reference.HasValue)
                _yaw = 0f;                 // getting in: face forward
            else if (!reference.HasValue && _reference.HasValue)
                _yaw = WorldYaw;           // getting out: keep looking the same way

            // Ease toward the seat's rotation instead of copying it, so the vehicle's tiny high-frequency
            // physics jitter doesn't shake the aim. Snaps on entering/leaving.
            if (reference.HasValue && _reference.HasValue && seatViewSmoothing > 0f)
            {
                float t = 1f - Mathf.Exp(-Time.deltaTime / seatViewSmoothing);
                _reference = Quaternion.Slerp(_reference.Value, reference.Value, t);
            }
            else
            {
                _reference = reference;
            }

            _yawLimit = yawLimit;
            UpdateTransforms();
        }

        /// <summary>
        /// Raise or lower the look rig above the character's root, e.g. while seated.
        /// Null = back to the prefab's standing height. Not owner-only: the rig exists on every machine (head aim
        /// targets are placed from it).
        /// </summary>
        public void SetEyeHeight(float? height)
        {
            if (yawPivot == null) return;

            if (!_eyeHeightCaptured)
            {
                _standingEyeHeight = yawPivot.localPosition.y;
                _eyeHeightCaptured = true;
            }

            Vector3 p = yawPivot.localPosition;
            p.y = height ?? _standingEyeHeight;
            yawPivot.localPosition = p;
        }

        /// <summary>
        /// Kick the aim (weapon recoil). Negative pitch = up. The kick eases in over a few frames and settles back at
        /// returnSpeed (the weapon's Recoil Return Speed; 0 = it stays), less whatever you pull back yourself.
        /// Everything still owed settles at the latest kick's speed (switching guns mid-settle carries it over).
        /// </summary>
        public void AddRecoil(float pitchRecoil, float yawRecoil, float returnSpeed)
        {
            _kickPending += new Vector2(pitchRecoil, yawRecoil);
            _recoilReturnSpeed = Mathf.Max(0f, returnSpeed);
        }

        // ============================================================
        // INTERNALS
        // ============================================================

        private void UpdateTransforms()
        {
            // Seated: yaw is relative to the seat and limited to its range.
            if (_reference.HasValue && _yawLimit < 180f)
                _yaw = Mathf.Clamp(Mathf.DeltaAngle(0f, _yaw), -_yawLimit, _yawLimit);

            if (yawPivot != null)
            {
                Quaternion baseRotation = _reference ?? Quaternion.identity;
                yawPivot.rotation = baseRotation * Quaternion.Euler(0f, _yaw, 0f);
            }

            if (pitchPivot != null)
            {
                pitchPivot.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
            }
        }

        /// <summary>
        /// The pending kick eases into the aim; what it moved is owed back, and eases back out (frame-rate independent).
        /// Both go through the same clamp as looking, so a kick can't take away any of the pitch range.
        /// </summary>
        private void UpdateRecoil(float dt)
        {
            if (_kickPending == Vector2.zero && _kickOwed == Vector2.zero) return;

            // Into the kick.
            Vector2 step = _kickPending * (1f - Mathf.Exp(-recoilSnappiness * dt));
            _kickPending -= step;
            Vector2 moved = Turn(step);
            if (_recoilReturnSpeed > 0f) _kickOwed += moved;

            // Settling back.
            if (_recoilReturnSpeed > 0f)
            {
                Vector2 back = _kickOwed * (1f - Mathf.Exp(-_recoilReturnSpeed * dt));
                _kickOwed -= back;
                Turn(-back);
            }

            // At rest once it's imperceptible, so this stops running.
            if (_kickPending.sqrMagnitude < 1e-6f) _kickPending = Vector2.zero;
            if (_kickOwed.sqrMagnitude < 1e-6f) _kickOwed = Vector2.zero;

            UpdateTransforms();
        }

        /// <summary>Turn the aim by (pitch, yaw) degrees, clamped; how far it actually turned.</summary>
        private Vector2 Turn(Vector2 by)
        {
            float pitchBefore = _pitch;
            _pitch = Mathf.Clamp(_pitch + by.x, pitchMin, pitchMax);
            _yaw = Mathf.Repeat(_yaw + by.y, 360f);
            return new Vector2(_pitch - pitchBefore, by.y);
        }

        /// <summary>
        /// What's still owed after a turn of this much: a turn against the kick pays it back, down to zero (never past:
        /// turning further is just aiming). A turn the same way as the kick leaves it as it is.
        /// </summary>
        private static float PayBack(float owed, float turned)
        {
            if (owed == 0f || Mathf.Sign(turned) == Mathf.Sign(owed)) return owed;
            float left = owed + turned;   // opposite signs: moves toward zero
            return Mathf.Sign(left) == Mathf.Sign(owed) ? left : 0f;
        }
    }
}
