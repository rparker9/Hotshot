using UnityEngine;
using Hotshot.Characters;
using Hotshot.Combat;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Builds the creature (a knot of lumps and some arms) and poses it every frame: the body first, then
    /// the arms, which start from it. Visual only: every machine does this for itself.
    /// </summary>
    [DefaultExecutionOrder(-10)]   // Awake: the hitboxes have to be there before Health looks for them
    [RequireComponent(typeof(ClaimantMotor))]
    public sealed class ClaimantBody : MonoBehaviour
    {
        // How much longer or shorter each arm is, times Uneven.
        private static readonly float[] LengthVariation = { 0.3f, -1f, 0.75f, -0.35f, 1f, -0.7f, 0.1f };

        // The lumps: where (x, y, z) and how big (radius).
        private static readonly Vector4[] Lumps =
        {
            new(0f, 0f, 0.12f, 0.42f), new(0.1f, 0.16f, -0.22f, 0.34f), new(-0.14f, -0.08f, -0.3f, 0.31f),
            new(0.05f, -0.14f, 0.36f, 0.3f), new(-0.06f, 0.2f, 0.2f, 0.27f),
        };

        private const float ChestHeight = 1.1f;   // m up a person
        private const float SeatedChestHeight = 0.9f;

        private ClaimantMotor _motor;
        private ClaimantProfile.Build _build;
        private int _armCount;
        private float _armLength;
        private ClaimantGait _gait;
        private readonly ClaimantCargoHands _cargoHands = new();
        private ClaimantLimp _limp;
        private Vector3[] _shoulders;
        private Vector3 _vehiclePosition;
        private bool _wasOnGround = true;
        private Vector3 _slip;      // hides the jump when the motor changes between ground and air
        private float _tumble;      // degrees
        private Transform _core;             // the body, above the motor's point on the ground
        private ClaimantArm[] _arms;
        private bool[] _touching;
        private ClaimantHitbox _hitbox;      // the knot in the middle; the arms have their own
        private bool _shown;                 // it has been on screen since it spawned
        private Transform[] _lumps;
        private Vector3[] _lumpOffset, _lumpVelocity;

        private float _phase;
        private float _height, _heightVelocity;
        private Vector3 _lastCore, _lastCoreVelocity;

        private void Awake()
        {
            _motor = GetComponent<ClaimantMotor>();
            _build = _motor.Profile.build;
            _armCount = _build.arms;   // once: the arms are only built once
            _armLength = _build.armLength;
            if (_build.material == null)
                Debug.LogError($"[ClaimantBody] {name}: no Material in its Profile.", this);

            _core = new GameObject("Core").transform;
            _core.SetParent(transform, false);
            _height = StandHeight;
            _core.localPosition = Vector3.up * (_height - ClaimantMotor.BodyHeight);
            _lastCore = _core.position;

            BuildArms();
            BuildLumps();
            _hitbox = new ClaimantHitbox(_core, "Hitbox", 0.45f);
        }

        public int ArmCount => _armCount;
        public ClaimantArm Arm(int index) => _arms[index];
        /// <summary>Which arm this hitbox is on. False if it's none of them.</summary>
        public bool TryFindArm(Hitbox hitbox, out int index)
        {
            for (index = 0; index < _arms.Length; index++)
                if (hitbox != null && hitbox.transform.IsChildOf(_arms[index].transform)) return true;
            return false;
        }
        /// <summary>The hand is where its job needs it: gripping the truck, or on the strap or the cargo.</summary>
        public bool IsTouching(int index) => _touching[index];

        /// <summary>Hands that have hold of something fixed: the truck, or straps and cargo that are still on it.</summary>
        public int HandsFixed
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _touching.Length; i++)
                {
                    JobKind kind = _motor.Jobs[i].Kind;
                    if (_touching[i] && kind != JobKind.Grab && !(_motor.IsCarrying && kind == JobKind.Carry)) count++;
                }
                return count;
            }
        }

        private float StandHeight => _armLength * 0.42f + 0.1f;

        private void BuildArms()
        {
            var shoulders = new Vector3[_armCount];
            _arms = new ClaimantArm[_armCount];
            _touching = new bool[_armCount];
            int pairs = (_armCount + 1) / 2;

            for (int i = 0; i < _armCount; i++)
            {
                bool middle = _armCount % 2 == 1 && i == _armCount - 1;   // an odd arm grows from the top
                float side = i % 2 == 0 ? -1f : 1f;
                shoulders[i] = middle
                    ? new Vector3(0f, 0.3f, -0.1f)
                    : new Vector3(side * 0.3f, 0.06f, 0.38f - 0.76f * (i / 2) / (pairs - 1));

                var arm = new GameObject($"Arm {i + 1}").AddComponent<ClaimantArm>();
                arm.transform.SetParent(_core, false);
                arm.transform.localPosition = shoulders[i];
                Vector3 bend = new((middle ? -0.4f : side) * 0.95f, 0.3f, -0.75f);   // out and back
                arm.Setup(_armLength * (1f + LengthVariation[i] * _build.uneven), bend, _build.material);
                arm.AddHitboxes();
                _arms[i] = arm;
            }
            _shoulders = shoulders;
            _gait = new ClaimantGait(shoulders);
            _limp = new ClaimantLimp(_armCount);
            if (_motor.Vehicle != null)
                _vehiclePosition = _motor.Vehicle.position;
        }

        private void BuildLumps()
        {
            _lumps = new Transform[Lumps.Length];
            _lumpOffset = new Vector3[Lumps.Length];
            _lumpVelocity = new Vector3[Lumps.Length];

            for (int i = 0; i < Lumps.Length; i++)
            {
                GameObject lump = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                lump.name = $"Lump {i + 1}";
                var sphere = lump.GetComponent<Collider>();
                sphere.enabled = false;   // Destroy only happens at the end of the frame
                Destroy(sphere);
                lump.GetComponent<MeshRenderer>().sharedMaterial = _build.material;
                lump.transform.SetParent(_core, false);
                lump.transform.localPosition = Lumps[i];
                lump.transform.localScale = Vector3.one * (Lumps[i].w * 2f);
                _lumps[i] = lump.transform;
            }
        }

        private void LateUpdate()
        {
            // Only there while it's spawned.
            if (_core.gameObject.activeSelf != _motor.IsSpawned) _core.gameObject.SetActive(_motor.IsSpawned);
            if (!_motor.IsSpawned)
            {
                _shown = false;
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.05f);   // a long hitch would blow up the springs
            if (dt <= 0f || _motor.Vehicle == null) return;   // the motor reports it

            bool onGround = _motor.OnGround;
            if (onGround && !_wasOnGround)
            {
                _gait.Restart();
                _height = StandHeight;
                _heightVelocity = 0f;
            }

            float speed = _motor.Velocity.magnitude;
            float rate = _build.cadence * Mathf.Lerp(0.5f, 1f, speed / 15f);   // slower bounds at low speed
            _phase = Mathf.Repeat(_phase + rate * dt, 1f);

            PoseCore(onGround, speed, dt);
            Vector3 bodyMoved = _core.position - _lastCore;
            PoseLumps(dt);
            _hitbox.Span(_core.TransformPoint(0f, 0.05f, 0.25f), _core.TransformPoint(0f, 0.05f, -0.25f));

            // Whoever holds the cargo places it: above the body, swinging with it.
            if (_motor.IsCarrying) _motor.Cargo.PlaceAt(_core.TransformPoint(new Vector3(0f, 0.75f, 0f)), _core.rotation);
            Vector3 vehicleMoved = _motor.Vehicle.position - _vehiclePosition;
            _vehiclePosition = _motor.Vehicle.position;

            for (int i = 0; i < _arms.Length; i++)
            {
                ClaimantArm arm = _arms[i];
                if (_motor.Jobs[i].Kind == JobKind.Severed)
                {
                    if (arm.gameObject.activeSelf) Sever(i);
                    continue;
                }
                arm.BendToward(ElbowDirection(i, onGround), dt);
                _touching[i] = false;
                if (_motor.IsCarrying && _motor.Jobs[i].Kind == JobKind.Carry && !_motor.IsHolding)
                {
                    // Off the truck with the cargo: this arm has hold of it, whatever the others are doing.
                    arm.Carry(bodyMoved);
                    _cargoHands.Move(i, arm, _motor.Cargo, _motor.Jobs[i]);
                    arm.Tick(dt);
                    continue;
                }
                switch (_motor.Situation)
                {
                    case ClaimantSituation.Air:
                        arm.Carry(bodyMoved);
                        if (_motor.Flight.Tumbling) _motor.Holds.Tumble(i, arm, _core.rotation, _shoulders[i], dt);
                        else if (_motor.Jobs[i].Kind == JobKind.Hold) _motor.Holds.Pose(i, arm, dt);   // grabbing
                        else Trail(i, arm);
                        _touching[i] = _motor.Jobs[i].Kind == JobKind.Hold && _motor.Holds.IsHolding(i);
                        break;
                    case ClaimantSituation.Holding:
                        arm.Carry(vehicleMoved);
                        DoJob(i, arm, dt);
                        continue;
                    case ClaimantSituation.Dead:
                        _limp.Move(i, arm, _motor, dt);
                        break;
                    case ClaimantSituation.Ground when _motor.Jobs[i].Kind == JobKind.Grab:
                        arm.Carry(bodyMoved);
                        ReachForPrey(i, arm, dt);
                        continue;
                    default:
                        _gait.Move(i, arm, _motor, rate, _phase);
                        break;
                }
                arm.Tick(dt);
            }
            _wasOnGround = onGround;
            _shown = true;
        }

        /// <summary>The arm comes off. Already gone when we first saw it (joined late): it's just not there.</summary>
        private void Sever(int index)
        {
            ClaimantArm arm = _arms[index];
            _touching[index] = false;
            if (_shown) SeveredArm.Drop(arm, _motor.Velocity, _build.material, _motor.GroundLayers);
            arm.gameObject.SetActive(false);
        }

        /// <summary>On the truck: the arm does its job, and notes whether the hand is where the job needs it.</summary>
        private void DoJob(int index, ClaimantArm arm, float dt)
        {
            ArmJob job = _motor.Jobs[index];
            switch (job.Kind)
            {
                case JobKind.Hold:
                    _motor.Holds.Pose(index, arm, dt);
                    arm.Tick(dt);
                    _touching[index] = _motor.Holds.IsHolding(index);
                    break;

                case JobKind.Slipped:
                    _motor.Holds.Flail(index, arm, dt);
                    arm.Tick(dt);
                    break;

                case JobKind.Grab:
                    ReachForPrey(index, arm, dt);
                    break;

                default:   // Pull or Carry
                    Vector3 point = _cargoHands.Move(index, arm, _motor.Cargo, job);
                    arm.Tick(dt);
                    _touching[index] = Vector3.Distance(arm.Hand, point) < 0.3f;
                    break;
            }
        }

        /// <summary>The hand goes for the person it's after. Too far off, it points at them, swaying: that's the warning.</summary>
        private void ReachForPrey(int index, ClaimantArm arm, float dt)
        {
            CharacterRoot prey = _motor.Prey;
            if (prey != null)
            {
                Vector3 chest = prey.transform.position + Vector3.up * (prey.IsSeated ? SeatedChestHeight : ChestHeight);
                Vector3 way = chest - arm.Root;
                bool inReach = way.magnitude < arm.Length;

                if (inReach) arm.ReachFor(chest, 14f);
                else arm.ReachFor(arm.Root + way.normalized * (arm.Length * 0.85f)
                                  + _core.right * (0.2f * Mathf.Sin(Time.time * 5f + index)), 6f);
                arm.Tick(dt);
                _touching[index] = inReach && Vector3.Distance(arm.Hand, chest) < 0.35f;
                return;
            }
            arm.Tick(dt);   // they've just gone: the server gives it something else to do
        }

        /// <summary>In the air with something else to do: the hand trails behind, spread out.</summary>
        private void Trail(int index, ClaimantArm arm)
        {
            Vector3 trail = _motor.Facing * new Vector3(_shoulders[index].x * 1.6f, -0.3f, -0.85f * arm.Length);
            arm.ReachFor(arm.Root + trail, 11f);
        }

        /// <summary>
        /// On the ground, elbows point out and back. On the truck, away from its surface and up. Dead, flat to one
        /// side, so the arms lie on the ground instead of arching over it.
        /// </summary>
        private Vector3 ElbowDirection(int index, bool onGround)
        {
            Vector3 shoulder = _shoulders[index];
            float side = Mathf.Abs(shoulder.x) < 0.01f ? -0.4f : Mathf.Sign(shoulder.x);
            if (_motor.Situation == ClaimantSituation.Dead)
            {
                Vector3 flat = Vector3.Cross(Vector3.up, _arms[index].Hand - _arms[index].Root).normalized;
                return _core.InverseTransformDirection(flat * Mathf.Sign(side));
            }
            return onGround
                ? new Vector3(side * 0.95f, 0.3f, -0.75f)
                : _core.InverseTransformDirection(_motor.Outward) * 0.9f + new Vector3(shoulder.x, 0.75f, shoulder.z * 0.8f);
        }

        private void PoseCore(bool onGround, float speed, float dt)
        {
            float effort = Mathf.Clamp01(speed / 8f);
            Vector3 place = Vector3.zero;   // off the ground, the motor is the middle of the body
            Quaternion tilt = Quaternion.identity;
            _tumble = _motor.Situation switch
            {
                ClaimantSituation.Air when _motor.Flight.Tumbling => _tumble + Mathf.Lerp(520f, 60f, _motor.SituationTime / 1.6f) * dt,
                ClaimantSituation.Dead => _tumble + 40f * speed * dt,   // rolls as it slides, and stops when it does
                _ => 0f,
            };

            if (onGround)
            {
                float wave = _phase * 2f * Mathf.PI;
                float bounce = 0.42f * Mathf.Max(-0.45f, Mathf.Sin(wave)) * effort;
                float crouch = _motor.IsCrouching ? 0.45f : 0f;

                // The height is a spring, so the body has weight instead of following the wave exactly.
                float pull = (StandHeight + bounce - crouch - _height) * 190f - _heightVelocity * 19f;
                _heightVelocity += pull * dt;
                _height += _heightVelocity * dt;

                // The motor holds the middle of the body at its standing height; this is the bounce around that.
                place = new Vector3(0f, _height - ClaimantMotor.BodyHeight, -0.18f * Mathf.Cos(wave + 0.6f) * effort);
                tilt = Quaternion.Euler(-24f * Mathf.Cos(wave) * effort, 0f, 0f);
            }
            else if (_motor.Situation == ClaimantSituation.Air && _motor.Flight.Aimed)
            {
                tilt = Quaternion.Euler(_motor.LeapProgress < 0.5f ? -28f : 14f, 0f, 0f);   // nose up, then down
            }
            else if (_motor.IsHolding)
            {
                // Heaving: the more hands pulling, the harder the whole body works at it.
                float effortShown = (float)_motor.Jobs.Count(JobKind.Pull, _arms.Length) / _arms.Length;
                place = Vector3.up * (0.12f * effortShown * Mathf.Sin(Time.time * 12f));
                tilt = Quaternion.Euler(0f, 0f, -43f * (Quaternion.Inverse(_motor.Facing) * _motor.Sway).x);
            }
            else
            {
                tilt = Quaternion.Euler(_tumble, 0f, _tumble * 0.35f);
            }

            Vector3 wanted = transform.position + _motor.Facing * place;
            if (onGround != _wasOnGround) _slip = _lastCore + _motor.Velocity * dt - wanted;
            _slip *= Mathf.Exp(-10f * dt);

            _core.position = wanted + _slip;
            _core.rotation = Quaternion.Slerp(_core.rotation, _motor.Facing * tilt, 1f - Mathf.Exp(-14f * dt));
        }

        /// <summary>Each lump is on its own spring, so the body squashes and trails.</summary>
        private void PoseLumps(float dt)
        {
            Vector3 velocity = (_core.position - _lastCore) / dt;
            Vector3 push = Vector3.ClampMagnitude((velocity - _lastCoreVelocity) / dt, 60f);
            push = _core.InverseTransformDirection(push);
            _lastCore = _core.position;
            _lastCoreVelocity = velocity;

            float stiffness = Mathf.Lerp(240f, 50f, _build.looseness);
            float damping = Mathf.Lerp(14f, 7f, _build.looseness);
            for (int i = 0; i < _lumps.Length; i++)
            {
                Vector3 pull = -_lumpOffset[i] * stiffness - _lumpVelocity[i] * damping
                             - push * ((0.5f + Lumps[i].w) * _build.looseness);
                _lumpVelocity[i] += pull * dt;
                _lumpOffset[i] = Vector3.ClampMagnitude(_lumpOffset[i] + _lumpVelocity[i] * dt, 0.3f);
                _lumps[i].localPosition = (Vector3)Lumps[i] + _lumpOffset[i];
            }
        }
    }
}