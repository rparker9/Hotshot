using UnityEngine;

namespace Hotshot.Player
{
    /// <summary>
    /// YOUR PLAYER ONLY (IOwnerOnly: PlayerRoot switches it on), presentation: moves your camera with your body. Footstep bob, a lean when
    /// strafing, and a dip when you land (deeper the faster you fell). Settings in CameraBobSettings.
    ///
    /// The bob is your body's own head movement, so its size, timing and shape come from the animations: it dips
    /// as each foot touches down, in step with your footstep sounds, and matches what other players see.
    /// Note: PlayerCamera already puts the camera at your body's eyes (PlayerSightline), so this bob comes on top of that
    /// (CameraBobSettings Strength is an extra share, not the whole bob). Strafe lean and landing dip are only here.
    ///
    /// It only hands an offset to PlayerCamera (SetViewOffset), which applies it in first person.
    /// The EyePoint never moves, so shots, reach and what other players see are unaffected.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(PlayerRoot), typeof(PlayerMovement), typeof(PlayerCamera))]
    [RequireComponent(typeof(PlayerLocomotionAnimation))]
    public sealed class PlayerCameraBob : MonoBehaviour, IOwnerOnly
    {
        [SerializeField] private CameraBobSettings settings;

        /// <summary>
        /// Seconds the head's slow-moving average takes to catch up: much longer than a step, much shorter than
        /// a change of gait. Subtracting it leaves only the per-step movement.
        /// </summary>
        private const float HeadMeanTime = 0.8f;

        private PlayerRoot _player;
        private PlayerMovement _motor;
        private PlayerCamera _camera;
        private PlayerLocomotionAnimation _body;

        private Vector3 _bob;             // eased footstep offset
        private float _bobRoll;
        private float _strafeRoll;

        private Vector3 _headMean;        // the head's slow-moving average, in the body's space
        private float _headTiltMean;
        private bool _hasHeadMean;

        private float _landStart = -1f;   // Time.time the current dip started, or -1
        private float _landDip;           // depth of the current dip (m)

        private void Awake()
        {
            _player = GetComponent<PlayerRoot>();
            _motor = GetComponent<PlayerMovement>();
            _camera = GetComponent<PlayerCamera>();
            _body = GetComponent<PlayerLocomotionAnimation>();
        }

        private void OnEnable()
        {
            if (settings == null)
            {
                Debug.LogError("[PlayerCameraBob] No CameraBobSettings assigned. No head bob.", this);
                enabled = false;
                return;
            }
            _motor.Landed += OnLanded;
        }

        private void OnDisable()
        {
            _motor.Landed -= OnLanded;   // safe even if it was never added
            if (_camera != null) _camera.SetViewOffset(Vector3.zero, Vector3.zero);
        }

        /// <summary>Runs in Update, so the camera (placed in LateTick) uses this frame's offset.</summary>
        private void Update()
        {
            float dt = Time.deltaTime;
            Vector2 input = _player.IsSeated ? Vector2.zero : _player.MoveInput;

            // ---- Footstep bob ----
            HeadMovement(dt, out Vector3 bobTarget, out float rollTarget);
            float ease = 1f - Mathf.Exp(-settings.smoothing * dt);
            _bob = Vector3.Lerp(_bob, bobTarget * settings.strength, ease);
            _bobRoll = Mathf.Lerp(_bobRoll, rollTarget * settings.strength, ease);

            // ---- Strafe lean ----
            _strafeRoll = Mathf.Lerp(_strafeRoll, -input.x * settings.strafeRoll,
                                     1f - Mathf.Exp(-settings.strafeRollSmoothing * dt));

            // ---- Landing dip (already smooth from its curve, so not eased again) ----
            float dip = 0f;
            if (_landStart >= 0f)
            {
                float t = (Time.time - _landStart) / settings.landingDuration;
                if (t >= 1f) _landStart = -1f;
                else dip = settings.landingCurve.Evaluate(t) * _landDip;
            }
            float nod = settings.maxDip > 0f ? dip / settings.maxDip * settings.pitchAtMaxDip : 0f;

            _camera.SetViewOffset(
                _bob + Vector3.down * dip,
                new Vector3(nod, 0f, _bobRoll + _strafeRoll));
        }

        /// <summary>
        /// Your body's head movement, measured from its root (so walking and turning don't count), minus
        /// its slow-moving average (so leaning into a run or crouching lower doesn't count either). What's left is
        /// the per-step bounce and sway, and the idle's breathing when still. Roll is the head's tilt, neck to head.
        /// </summary>
        private void HeadMovement(float dt, out Vector3 offset, out float roll)
        {
            offset = Vector3.zero;
            roll = 0f;
            Transform root = _body.ModelRoot, head = _body.HeadBone, neck = _body.NeckBone;
            if (root == null || head == null || neck == null) return;   // PlayerLocomotionAnimation already logged it

            Vector3 h = root.InverseTransformPoint(head.position);
            Vector3 n = root.InverseTransformPoint(neck.position);
            float tilt = Mathf.Atan2(h.x - n.x, h.y - n.y) * Mathf.Rad2Deg;   // + = head tipped right

            if (!_hasHeadMean)
            {
                _headMean = h;
                _headTiltMean = tilt;
                _hasHeadMean = true;
            }
            float k = 1f - Mathf.Exp(-dt / HeadMeanTime);
            _headMean = Vector3.Lerp(_headMean, h, k);
            _headTiltMean = Mathf.Lerp(_headTiltMean, tilt, k);

            offset = new Vector3(h.x - _headMean.x, h.y - _headMean.y, 0f);
            roll = -(tilt - _headTiltMean);   // camera roll: positive z tips left
        }

        /// <summary>From PlayerMovement (owner): we hit the ground falling at this speed (m/s).</summary>
        private void OnLanded(float fallSpeed)
        {
            if (fallSpeed < settings.minLandingSpeed) return;
            float depth = Mathf.Min(settings.maxDip, (fallSpeed - settings.minLandingSpeed) * settings.dipPerSpeed);

            // A new landing during a dip only replaces it if it's harder.
            if (_landStart >= 0f && depth <= _landDip) return;
            _landDip = depth;
            _landStart = Time.time;
        }
    }
}
