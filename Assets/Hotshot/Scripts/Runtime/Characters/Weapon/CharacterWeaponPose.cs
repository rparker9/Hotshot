using UnityEngine;
using Hotshot.Combat;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// EVERY BODY, presentation: the gun in the body's hands. Runs on every machine from the same inputs
    /// (CharacterSightline; the synced weapon, aiming, sprinting and reloading state; the Fired event), so
    /// everyone sees the same pose you do. Nothing here affects where shots go.
    ///
    /// Update, the gun's state:
    ///   - which model is shown: spawned in Hand Socket; a new one swaps in once the old one is fully away;
    ///   - Out (0..1): how far the gun is out, over the weapon's Draw Time, both ways. It raises the gun from
    ///     low ready (drawing) and lowers it back (putting away, switching); CharacterUpperBodyAnimation fades its
    ///     layer with it. Only synced state and the weapon asset decide it, so every machine agrees;
    ///   - Ads (0..1): how far into aiming, eased over the weapon's ADS Time; PlayerCamera zooms with it.
    /// LateTick, the pose (after CharacterSightline and PlayerCamera, in CharacterRoot's frame order):
    ///   1. relative to the sightline: the weapon's Hip pose, blending to its ADS pose (Sight at ADS Sight
    ///      Position), plus low ready (by how far it's not out), sprint pose, bob (a figure-eight in step with the
    ///      stride, from code: the eyes are stabilized, so the animation's own bounce doesn't reach the gun), sway
    ///      (steadier when aiming) and kick;
    ///   2. hands (CharacterWeaponPose.Arms.cs): right hand so the Hand Socket lands on the handle, then the gun is placed
    ///      exactly (sights line up even if the arm falls short); left hand onto the gun's Left Hand Grip.
    /// Drawing and putting away aren't excluded: only the owner knows their timing, and the body has no draw
    /// clips, so the gun is held in pose from the start, the same on every machine.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterShooting), typeof(CharacterSightline))]
    public sealed partial class CharacterWeaponPose : MonoBehaviour
    {
        [Header("Gun")]
        [Tooltip("Empty child of the right hand bone. The gun's root (its handle) goes exactly here.")]
        [SerializeField] private Transform handSocket;

        [Header("Low Ready (drawing and putting away)")]
        [Tooltip("Where the gun is when it's just coming out or nearly away, as an offset from its hip pose, " +
                 "relative to the eyes. Drawing raises it from here over the weapon's Draw Time.")]
        [Unit("m")] [SerializeField] private Vector3 lowReadyPosition = new(0.02f, -0.22f, -0.1f);
        [Tooltip("Tilt at low ready (pitch, yaw, roll): positive pitch points the muzzle down.")]
        [Unit("°")] [SerializeField] private Vector3 lowReadyRotation = new(55f, -15f, 20f);

        [Header("Blend")]
        [Tooltip("Seconds to hand the gun between the animation clips and this pose, when it first comes into the hands")]
        [Unit("s")] [SerializeField, Min(0.01f)] private float poseBlendTime = 0.15f;

        [Header("Sprint (not while aiming)")]
        [Tooltip("Extra offset while sprinting, relative to the eyes")]
        [Unit("m")] [SerializeField] private Vector3 sprintPosition = new(0.03f, -0.06f, -0.06f);
        [Tooltip("Extra tilt while sprinting (pitch, yaw, roll)")]
        [Unit("°")] [SerializeField] private Vector3 sprintRotation = new(20f, -25f, 10f);
        [Unit("s")] [SerializeField, Min(0.01f)] private float sprintBlendTime = 0.2f;

        [Header("Bob (on foot, in step with the stride)")]
        [Tooltip("How far (m) the gun dips at each footstep and rises between them, at a run. Walking is half; " +
                 "sprinting is Sprint Bob times this. 0 = no bob.")]
        [Unit("m")] [SerializeField, Min(0f)] private float bobHeight = 0.01f;
        [Tooltip("How far (m) the gun swings to each side over a stride (toward the foot that's down), at a run. " +
                 "With Bob Height it traces a figure-eight.")]
        [Unit("m")] [SerializeField, Min(0f)] private float bobSide = 0.005f;
        [Tooltip("The bob at a full sprint, as a share of the bob at a run. Higher = a livelier sprint.")]
        [SerializeField, Range(0f, 3f)] private float sprintBob = 1.5f;
        [Tooltip("Share of the bob left while aiming down sights. Lower = steadier sights.")]
        [SerializeField, Range(0f, 1f)] private float bobWhileAiming = 0.1f;
        [Tooltip("How quickly the bob grows and dies away as you start and stop moving. Lower = softer.")]
        [SerializeField, Min(0.1f)] private float bobFade = 8f;

        [Header("Kick")]
        [Tooltip("How much of the weapon's Kick Pitch, Yaw and Roll turns the gun, at the hip and when aiming. " +
                 "Lower = a steadier gun. Kick Back is always whole: a shouldered gun still comes into the shoulder.")]
        [SerializeField] private Vector2 kickTiltHipAds = new(1f, 0.4f);
        [Tooltip("How much faster the push back springs than the turn (× the weapon's Kick Frequency). Higher = the gun " +
                 "hits the shoulder sooner, before the muzzle rises.")]
        [SerializeField, Range(1f, 4f)] private float kickBackSpeedup = 1.5f;
        [Tooltip("Most the kick can turn the gun, however fast it fires (quick shots add up).")]
        [Unit("°")] [SerializeField, Range(1f, 90f)] private float kickMaxTurn = 30f;

        private CharacterShooting _shooting;
        private CharacterRoot _player;
        private CharacterSightline _sightline;
        private CharacterWeaponFx _fx;
        private bool _ready;

        private WeaponModel _model;
        private WeaponDefinition _shown;   // the gun whose model is in the hand (null = none)
        private float _out;                // 0..1: how far the gun is out
        private float _adsLinear;          // 0..1, linear over ADS Time

        private float _blend;              // 0 = animation clips hold the gun, 1 = this pose
        private float _sprint;
        private readonly WeaponKick _kick = new();
        private float _firingUntil;        // still firing until then, going by the shots
        private float _tremble;            // 0..1: how much of the weapon's Tremble, eased; builds with its rate of fire
        private Vector2 _sway;
        private Vector2 _bob;              // this frame's bob offset (x side, y up), eye space
        private float _bobAmount;          // 0.. eased: how much bob (gait, and fading in and out)
        private Quaternion _lastAim;
        private bool _hasLastAim;

        private WeaponModel _sightModel;   // the model _sightLocal was measured on
        private Vector3 _sightLocal;       // the Sight, in the gun root's space

        // ---- For CharacterUpperBodyAnimation and PlayerCamera ----
        /// <summary>The weapon whose model is in the hand (null = none).</summary>
        public WeaponDefinition Shown => _shown;
        /// <summary>The gun model in the hand (null = none).</summary>
        public WeaponModel Model => _model;
        /// <summary>How far the gun is out, 0..1: rises over the weapon's Draw Time, falls the same way.</summary>
        public float Out => _out;
        /// <summary>How far into aiming down sights, 0..1, eased (smooth start and end) over ADS Time.</summary>
        public float Ads => Mathf.SmoothStep(0f, 1f, _adsLinear);
        /// <summary>Out and aiming (the synced state), with the shown gun.</summary>
        public bool IsAimingShown => _out > 0f && _shown == _shooting.Weapon && _shooting.IsAiming && _shooting.IsArmed;
        /// <summary>The kick's turn right now (degrees: x up, y right, z roll), before the hip/aiming scale. Debug panel.</summary>
        internal Vector3 KickTurn => _kick.Turn;
        /// <summary>The kick's push back right now (m). Debug panel.</summary>
        internal float KickBack => _kick.Back;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake()
        {
            _shooting = GetComponent<CharacterShooting>();
            _player = GetComponent<CharacterRoot>();
            _sightline = GetComponent<CharacterSightline>();
            _fx = GetComponent<CharacterWeaponFx>();
            InitArms();
        }

        /// <summary>The character spawned on the network. CharacterRoot calls this.</summary>
        internal void OnPlayerSpawned()
        {
            string missing = handSocket == null ? "a Hand Socket (an empty under the right hand bone)"
                           : _sightline == null ? "a CharacterSightline on the character root"
                           : !ArmsReady ? "working hand IK (see the error above)"
                           : null;
            if (missing != null)
            {
                Debug.LogError($"[CharacterWeaponPose] {name}: needs {missing}. No gun on this body.", this);
                return;
            }

            _shooting.Fired += OnFired;
            _ready = true;
        }

        /// <summary>The character is leaving the network. CharacterRoot calls this.</summary>
        internal void OnPlayerDespawned()
        {
            if (!_ready) return;
            _shooting.Fired -= OnFired;
            _ready = false;
        }

        private void OnFired()
        {
            if (_shown == null) return;
            _kick.Add(_shown, _shooting.ShotSide, kickBackSpeedup, _shooting.ShotStrength);
            _firingUntil = Time.time + _shooting.FiringLasts;
        }

        // ============================================================
        // STATE (Update)
        // ============================================================

        private void Update()
        {
            if (!_ready) return;
            float dt = Time.deltaTime;

            // A different gun in hand: once the old one is fully away, swap the model.
            WeaponDefinition want = _shooting.Weapon;
            if (want != _shown && (_shown == null || _out <= 0f))
                Show(want);

            // Out rises and falls over the weapon's Draw Time (the same asset everywhere, so every machine agrees).
            bool armed = _shooting.IsArmed && want == _shown && _model != null;   // false while putting one away
            float drawTime = _shown != null ? _shown.handling.drawTime : 0f;
            _out = drawTime > 0f ? Mathf.MoveTowards(_out, armed ? 1f : 0f, dt / drawTime) : (armed ? 1f : 0f);
            if (_model != null) _model.SetVisible(_out > 0f);

            bool aiming = armed && _shooting.IsAiming;
            _adsLinear = _shown != null ? Mathf.MoveTowards(_adsLinear, aiming ? 1f : 0f, dt / _shown.handling.adsTime) : 0f;
        }

        /// <summary>Put this gun's model in the hand (null = none).</summary>
        private void Show(WeaponDefinition def)
        {
            if (_model != null) Destroy(_model.gameObject);
            _model = null;
            _shown = def;
            if (def == null) return;

            if (def.modelPrefab == null)
            {
                Debug.LogError($"[CharacterWeaponPose] Weapon '{def.name}' has no Model Prefab.", this);
                return;
            }

            _model = WeaponModel.Spawn(def.modelPrefab, handSocket);
            _model.SetVisible(false);
            if (_fx != null) _fx.SetModelMuzzle(_model.Muzzle);
        }

        // ============================================================
        // POSE (LateTick)
        // ============================================================

        /// <summary>
        /// Per-frame, instead of LateTick, while the body is limp (ragdoll): the gun sits on the hand socket, and the
        /// held pose starts over from zero, so it blends back in after getting up.
        /// Without this the gun keeps the offset from the hand it had in the last held frame (the held pose is
        /// placed from the eyes, not the hand), and swings around the tumbling hand at that distance.
        /// </summary>
        internal void LimpTick()
        {
            if (!_ready) return;
            if (_model != null) _model.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            _blend = 0f;
            _hasLastAim = false;
            _kick.Reset();
            _firingUntil = 0f;
            _tremble = 0f;
        }

        /// <summary>Per-frame presentation. CharacterRoot calls this, in its frame order.</summary>
        internal void LateTick()
        {
            if (!_ready) return;
            float dt = Time.deltaTime;

            WeaponModel model = _model;
            WeaponDefinition def = _shown;
            float ads = Ads;

            // Posed whenever the gun is out at all (so drawing raises it and putting away lowers it). Only synced
            // state, so every machine agrees.
            bool holding = model != null && def != null && _out > 0f;
            _blend = Mathf.MoveTowards(_blend, holding ? 1f : 0f, dt / poseBlendTime);

            // Curl the fingers (the grip layer) as far as the gun is out. Applies from the next animation update.
            ApplyGrip();


            if (model == null || def == null || _blend <= 0f || !_sightline.IsReady)
            {
                // Back on the socket exactly, for the clips (the pose moves it off).
                if (model != null) model.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                _hasLastAim = false;
                return;
            }

            if (model != _sightModel) MeasureSight(model);

            Pose eye = new(_sightline.EyePosition, _sightline.AimRotation);
            _kick.Update(def, dt, kickBackSpeedup, kickMaxTurn);
            bool firing = Time.time < _firingUntil;
            float shake = Mathf.Max(firing ? def.firing.RateAt(_shooting.Spin) : 0f, _shooting.ChargeShake);
            _tremble = Mathf.MoveTowards(_tremble, shake, dt / (shake > 0f ? TrembleIn : TrembleOut));
            UpdateSway(def, eye.rotation, dt);
            UpdateBob(dt);
            bool sprinting = !_player.IsSeated && _player.IsSprinting && !_shooting.IsAiming;
            _sprint = Mathf.MoveTowards(_sprint, sprinting ? 1f : 0f, dt / sprintBlendTime);

            // The gun: the animation's pose (on the hand socket) blended toward the held pose.
            Pose target = HeldPose(def, ads, eye);
            float w = Mathf.SmoothStep(0f, 1f, _blend);
            Pose gun = new(Vector3.Lerp(handSocket.position, target.position, w),
                           Quaternion.Slerp(handSocket.rotation, target.rotation, w));

            // Right hand on the handle, then the gun exactly where it should be, even if the arm fell short.
            Pose hand = RightHandPoseFor(handSocket, gun);
            SolveArm(ArmSide.Right, hand.position, hand.rotation, 1f, def.name);
            model.transform.SetPositionAndRotation(gun.position, gun.rotation);

            // Left hand on its grip: fixed on the gun, so it follows every bit of sway and kick.
            // Blended in with the pose.
            Transform grip = model.LeftHandGrip;
            if (grip != null)
                SolveArm(ArmSide.Left, grip.position, grip.rotation, w, def.name);
        }

        /// <summary>Where the gun's root (handle) goes this frame, in world space, relative to the eyes.</summary>
        private Pose HeldPose(WeaponDefinition def, float ads, Pose eye)
        {
            // Hip: from the weapon. ADS: barrel straight ahead, the Sight at ADS Sight Position.
            Quaternion hipRot = Quaternion.Euler(def.holding.hipRotation);
            Vector3 adsPos = def.holding.adsSightPosition - _sightLocal;

            Vector3 pos = Vector3.Lerp(def.holding.hipPosition, adsPos, ads);
            Quaternion rot = Quaternion.Slerp(hipRot, Quaternion.identity, ads);

            // Low ready: the further the gun is from being out, the lower and more tucked in it sits.
            float lowered = 1f - Mathf.SmoothStep(0f, 1f, _out);
            pos += lowReadyPosition * lowered;
            rot = Quaternion.Euler(lowReadyRotation * lowered) * rot;

            float sprint = Mathf.SmoothStep(0f, 1f, _sprint);
            pos += sprintPosition * sprint;
            rot = Quaternion.Euler(sprintRotation * sprint) * rot;

            pos += (Vector3)_bob * Mathf.Lerp(1f, bobWhileAiming, ads);

            float steady = Mathf.Lerp(1f, def.sway.adsSteadiness, ads);
            rot = Quaternion.Euler(_sway.x * steady, _sway.y * steady, 0f) * rot;

            // Kick: turned (up = negative pitch), then pushed back toward the eyes.
            Vector3 turn = _kick.Turn * Mathf.Lerp(kickTiltHipAds.x, kickTiltHipAds.y, ads);
            if (_tremble > 0f && def.kick.tremble > 0f)
                turn += Shiver() * (def.kick.tremble * _tremble * Mathf.Lerp(kickTiltHipAds.x, kickTiltHipAds.y, ads));
            rot = Quaternion.Euler(-turn.x, turn.y, turn.z) * rot;
            pos.z -= _kick.Back;

            return new Pose(eye.position + eye.rotation * pos, eye.rotation * rot);
        }

        private const float TrembleIn = 0.1f, TrembleOut = 0.25f;   // s
        private const float TrembleSpeed = 17f;   // shivers a second, about

        /// <summary>A steady shiver: about -1 to 1 on each axis, never still.</summary>
        private static Vector3 Shiver()
        {
            float time = Time.time % 1000f * TrembleSpeed;
            return new Vector3(Mathf.PerlinNoise(time, 3f) - 0.5f, Mathf.PerlinNoise(time, 13f) - 0.5f, Mathf.PerlinNoise(time, 23f) - 0.5f) * 2f;
        }

        /// <summary>
        /// Bob: a figure-eight in step with the stride clock (CharacterLocomotionAnimation.StrideCycle, every machine): lowest
        /// as each foot comes down, highest between; over to the side of the foot that's down. Half at a walk, all of
        /// it at a run, Sprint Bob at a sprint. Eases in and out as you start and stop; none seated or in the air.
        /// </summary>
        private void UpdateBob(float dt)
        {
            CharacterLocomotionAnimation body = _player.Locomotion;
            float target = 0f;
            if (body != null && body.IsStepping && !_player.IsSeated)
            {
                float gait = body.Gait;   // 0 still, 1 walk, 2 run, 3 sprint
                target = gait <= 2f ? gait * 0.5f : Mathf.Lerp(1f, sprintBob, Mathf.Clamp01(gait - 2f));
            }
            _bobAmount = Mathf.Lerp(_bobAmount, target, 1f - Mathf.Exp(-bobFade * dt));
            if (body == null || _bobAmount < 1e-4f)
            {
                _bob = Vector2.zero;
                return;
            }

            float angle = body.StrideCycle * 2f * Mathf.PI;   // one turn per stride (two steps)
            _bob = new Vector2(Mathf.Sin(angle) * bobSide, -Mathf.Cos(2f * angle) * bobHeight) * _bobAmount;
        }

        /// <summary>Where the Sight is relative to the gun's root (fixed per model).</summary>
        private void MeasureSight(WeaponModel model)
        {
            _sightModel = model;
            if (model.Sight == null)
            {
                Debug.LogError($"[CharacterWeaponPose] Gun model '{model.name}' has no Sight, so aiming can't line up " +
                               "its sights. Using a guess 7 cm above the handle.", model);
                _sightLocal = new Vector3(0f, 0.07f, 0f);
                return;
            }
            Transform root = model.transform;
            _sightLocal = Quaternion.Inverse(root.rotation) * (model.Sight.position - root.position);
        }

        /// <summary>Sway: the gun lags behind how fast the aim turns (mouse, or the vehicle turning).</summary>
        private void UpdateSway(WeaponDefinition def, Quaternion aim, float dt)
        {
            Vector2 turnRate = Vector2.zero;
            if (_hasLastAim && dt > 0f)
            {
                Vector3 d = (Quaternion.Inverse(_lastAim) * aim).eulerAngles;
                turnRate = new Vector2(Mathf.DeltaAngle(0f, d.x), Mathf.DeltaAngle(0f, d.y)) / dt;
            }
            _lastAim = aim;
            _hasLastAim = true;

            Vector2 swayTarget = Vector2.ClampMagnitude(-turnRate * def.sway.amount, def.sway.max);
            _sway = Vector2.Lerp(_sway, swayTarget, 1f - Mathf.Exp(-def.sway.smoothing * dt));
        }
    }
}
