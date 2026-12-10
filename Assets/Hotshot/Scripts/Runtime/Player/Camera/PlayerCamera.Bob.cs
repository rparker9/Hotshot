using UnityEngine;
using Hotshot.Characters;

namespace Hotshot.Player
{
    /// <summary>
    /// Bob: moves your first-person camera with your body. Footstep bob, a lean when strafing, and a dip when you land
    /// (deeper the faster you fell). Settings in CameraBobSettings (Bob Settings).
    ///
    /// The bob is your body's own head movement, so its size, timing and shape come from the animations: it dips
    /// as each foot touches down, in step with your footstep sounds, and matches what other players see.
    /// Note: the camera already sits at your body's eyes (CharacterSightline), so this bob comes on top of that
    /// (CameraBobSettings Strength is an extra share, not the whole bob). Strafe lean and landing dip are only here.
    ///
    /// First person only, and only the camera moves: the EyePoint never does, so shots, reach and what other
    /// players see are unaffected.
    ///
    /// Fades out while aiming down sights: the gun is placed from the eyes, so any bob would pull the sights off
    /// the reticle. Off while knocked down or getting up, and the head's average starts over whenever you're
    /// knocked down, get up, sit or stand, so the old pose doesn't leak into the bob afterwards.
    /// </summary>
    public sealed partial class PlayerCamera
    {
        [Header("Head bob")]
        [SerializeField] private CameraBobSettings bobSettings;

        /// <summary>
        /// Seconds the head's slow-moving average takes to catch up: much longer than a step, much shorter than
        /// a change of gait. Subtracting it leaves only the per-step movement.
        /// </summary>
        private const float HeadMeanTime = 0.8f;

        private Vector3 _bob;             // eased footstep offset
        private float _bobRoll;
        private float _strafeRoll;

        private Vector3 _headMean;        // the head's slow-moving average, in the body's space
        private float _headTiltMean;
        private bool _hasHeadMean;
        private bool _wasSeated;          // seat or ragdoll changed since last frame: the average starts over
        private bool _wasDown;

        private float _landStart = -1f;   // Time.time the current dip started, or -1
        private float _landDip;           // depth of the current dip (m)
        private bool _bobOn;

        private void EnableBob()
        {
            if (bobSettings == null)
            {
                Debug.LogError($"[PlayerCamera] {name}: no Bob Settings (CameraBobSettings) assigned. No head bob.", this);
                return;
            }
            if (_player.Movement != null) _player.Movement.Landed += OnLanded;
            _bobOn = true;
        }

        private void DisableBob()
        {
            if (_bobOn && _player.Movement != null) _player.Movement.Landed -= OnLanded;
            _bobOn = false;
            _viewOffset = Vector3.zero;
            _viewTilt = Quaternion.identity;
        }

        /// <summary>Every frame, before the camera is placed: this frame's bob offset and tilt.</summary>
        private void UpdateBob(float dt)
        {
            if (!_bobOn) return;
            Vector2 input = _player.IsSeated ? Vector2.zero : _player.MoveInput;

            // ---- Footstep bob ----
            // Calmer at a sprint: from all of it at a run to Sprint Bob's share at full sprint.
            HeadMovement(dt, out Vector3 bobTarget, out float rollTarget);
            float gait = _player.Locomotion != null ? _player.Locomotion.Gait : 0f;
            float calm = Mathf.Lerp(1f, bobSettings.sprintBob, Mathf.Clamp01(gait - 2f));
            float roll = Mathf.Clamp(rollTarget * bobSettings.rollStrength * calm, -bobSettings.maxRoll, bobSettings.maxRoll);
            float ease = 1f - Mathf.Exp(-bobSettings.smoothing * dt);
            _bob = Vector3.Lerp(_bob, bobTarget * (bobSettings.strength * calm), ease);
            _bobRoll = Mathf.Lerp(_bobRoll, roll, ease);

            // ---- Strafe lean ----
            _strafeRoll = Mathf.Lerp(_strafeRoll, -input.x * bobSettings.strafeRoll,
                                     1f - Mathf.Exp(-bobSettings.strafeRollSmoothing * dt));

            // ---- Landing dip (already smooth from its curve, so not eased again) ----
            float dip = 0f;
            if (_landStart >= 0f)
            {
                float t = (Time.time - _landStart) / bobSettings.landingDuration;
                if (t >= 1f) _landStart = -1f;
                else dip = bobSettings.landingCurve.Evaluate(t) * _landDip;
            }
            float nod = bobSettings.maxDip > 0f ? dip / bobSettings.maxDip * bobSettings.pitchAtMaxDip : 0f;

            // Position in the yaw pivot's space (so "down" stays down when you look up or down); tilt in degrees.
            // Fades out while aiming, so the sights stay on the reticle (the gun is placed from the eyes, not the camera).
            float steady = 1f - AimAmount(out _);
            _viewOffset = (_bob + Vector3.down * dip) * steady;
            _viewTilt = Quaternion.Euler(nod * steady, 0f, (_bobRoll + _strafeRoll) * steady);
        }

        /// <summary>
        /// Your body's head movement, measured from its root (so walking and turning don't count), minus
        /// its slow-moving average (so leaning into a run or crouching lower doesn't count either). What's left is
        /// the per-step bounce and sway, and the idle's breathing when still.
        /// Roll is the head's tilt on its neck: the neck-to-head line against the chest-to-neck line, both seen along
        /// the body's facing. Leaning forward (sprinting) and twisting or rocking the chest (gun poses) move both lines
        /// together, so they don't count. Measuring against the body's root instead read them as huge, jerky rolls.
        /// </summary>
        private void HeadMovement(float dt, out Vector3 offset, out float roll)
        {
            offset = Vector3.zero;
            roll = 0f;
            // Knocked down or getting up: the bones are physics or blending out of the fallen pose, not walking.
            // Seated and on foot hold the head differently. Either change starts the average over (below), so the
            // old pose doesn't drain out of it for seconds as a tilt or offset.
            bool down = _player.Ragdoll != null && _player.Ragdoll.IsDown;
            bool seated = _player.IsSeated;
            if (down != _wasDown || seated != _wasSeated) _hasHeadMean = false;
            _wasDown = down;
            _wasSeated = seated;
            if (down) return;

            CharacterLocomotionAnimation body = _player.Locomotion;
            if (body == null) return;
            Transform root = body.ModelRoot, head = body.HeadBone, neck = body.NeckBone;
            if (root == null || head == null || neck == null) return;   // CharacterLocomotionAnimation already logged it
            Transform chest = neck.parent;   // the bone the neck hangs from (chest or upper chest)
            if (chest == null) return;

            Vector3 h = root.InverseTransformPoint(head.position);

            // The head's tilt on its neck, around the body's facing (+ = tipped left, like camera roll).
            Vector3 facing = root.forward;
            Vector3 torsoUp = Vector3.ProjectOnPlane(neck.position - chest.position, facing);
            Vector3 headUp = Vector3.ProjectOnPlane(head.position - neck.position, facing);
            float tilt = torsoUp.sqrMagnitude > 1e-6f && headUp.sqrMagnitude > 1e-6f
                ? Vector3.SignedAngle(torsoUp, headUp, facing)
                : 0f;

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
            roll = tilt - _headTiltMean;   // camera roll follows the head: positive z tips left
        }

        /// <summary>From CharacterMovement (owner): we hit the ground falling at this speed (m/s).</summary>
        private void OnLanded(float fallSpeed)
        {
            if (fallSpeed < bobSettings.minLandingSpeed) return;
            float depth = Mathf.Min(bobSettings.maxDip, (fallSpeed - bobSettings.minLandingSpeed) * bobSettings.dipPerSpeed);

            // A new landing during a dip only replaces it if it's harder.
            if (_landStart >= 0f && depth <= _landDip) return;
            _landDip = depth;
            _landStart = Time.time;
        }
    }
}
