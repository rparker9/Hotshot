using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Builds the creature (a knot of lumps and some arms) and poses it every frame: the body first, then
    /// the arms, which start from it. Visual only: every machine does this for itself.
    /// </summary>
    [RequireComponent(typeof(ClaimantMotor))]
    public sealed class ClaimantBody : MonoBehaviour
    {
        [Header("Build (read when Play starts)")]
        [SerializeField] private Material material;
        [SerializeField, Range(4, 7)] private int armCount = 5;
        [Unit("m")][SerializeField, Min(1f)] private float armLength = 2.6f;
        [Tooltip("How different the arms are in length. 0 looks like a spider.")]
        [SerializeField, Range(0f, 0.5f)] private float uneven = 0.36f;

        [Header("Motion")]
        [Tooltip("Bounds per second at full speed.")]
        [SerializeField, Range(1f, 5f)] private float cadence = 2.5f;
        [Tooltip("How much the lumps of the body trail behind its movement.")]
        [SerializeField, Range(0f, 1f)] private float looseness = 0.5f;

        // How much longer or shorter each arm is, times Uneven.
        private static readonly float[] LengthVariation = { 0.3f, -1f, 0.75f, -0.35f, 1f, -0.7f, 0.1f };

        // The lumps: where (x, y, z) and how big (radius).
        private static readonly Vector4[] Lumps =
        {
            new(0f, 0f, 0.12f, 0.42f), new(0.1f, 0.16f, -0.22f, 0.34f), new(-0.14f, -0.08f, -0.3f, 0.31f),
            new(0.05f, -0.14f, 0.36f, 0.3f), new(-0.06f, 0.2f, 0.2f, 0.27f),
        };

        private ClaimantMotor _motor;
        private ClaimantGait _gait;
        private Transform _core;             // the body, above the motor's point on the ground
        private ClaimantArm[] _arms;
        private Transform[] _lumps;
        private Vector3[] _lumpOffset, _lumpVelocity;

        private float _phase;
        private float _height, _heightVelocity;
        private Vector3 _lastCore, _lastCoreVelocity;

        private void Awake()
        {
            _motor = GetComponent<ClaimantMotor>();
            if (material == null)
                Debug.LogError($"[ClaimantBody] {name}: no Material.", this);

            _core = new GameObject("Core").transform;
            _core.SetParent(transform, false);
            _height = StandHeight;
            _core.localPosition = Vector3.up * _height;
            _lastCore = _core.position;

            BuildArms();
            BuildLumps();
        }

        private float StandHeight => armLength * 0.42f + 0.1f;

        private void BuildArms()
        {
            var shoulders = new Vector3[armCount];
            _arms = new ClaimantArm[armCount];
            int pairs = (armCount + 1) / 2;

            for (int i = 0; i < armCount; i++)
            {
                bool middle = armCount % 2 == 1 && i == armCount - 1;   // an odd arm grows from the top
                float side = i % 2 == 0 ? -1f : 1f;
                shoulders[i] = middle
                    ? new Vector3(0f, 0.3f, -0.1f)
                    : new Vector3(side * 0.3f, 0.06f, 0.38f - 0.76f * (i / 2) / (pairs - 1));

                var arm = new GameObject($"Arm {i + 1}").AddComponent<ClaimantArm>();
                arm.transform.SetParent(_core, false);
                arm.transform.localPosition = shoulders[i];
                Vector3 bend = new((middle ? -0.4f : side) * 0.95f, 0.3f, -0.75f);   // out and back
                arm.Setup(armLength * (1f + LengthVariation[i] * uneven), bend, material);
                _arms[i] = arm;
            }
            _gait = new ClaimantGait(shoulders);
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
                lump.GetComponent<MeshRenderer>().sharedMaterial = material;
                lump.transform.SetParent(_core, false);
                lump.transform.localPosition = Lumps[i];
                lump.transform.localScale = Vector3.one * (Lumps[i].w * 2f);
                _lumps[i] = lump.transform;
            }
        }

        private void LateUpdate()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);   // a long hitch would blow up the springs
            if (dt <= 0f) return;

            float speed = _motor.Velocity.magnitude;
            float rate = cadence * Mathf.Lerp(0.5f, 1f, speed / 15f);   // slower bounds at low speed
            _phase = Mathf.Repeat(_phase + rate * dt, 1f);

            PoseCore(Mathf.Clamp01(speed / 8f), dt);
            PoseLumps(dt);

            for (int i = 0; i < _arms.Length; i++)
            {
                _gait.Move(i, _arms[i], _motor, rate, _phase);
                _arms[i].Tick(dt);
            }
        }

        /// <summary>Thrown up and forward, nose up as it rises and down as it falls.</summary>
        private void PoseCore(float effort, float dt)
        {
            float wave = _phase * 2f * Mathf.PI;
            float bounce = 0.42f * Mathf.Max(-0.45f, Mathf.Sin(wave)) * effort;

            // The height is a spring, so the body has weight instead of following the wave exactly.
            float pull = (StandHeight + bounce - _height) * 190f - _heightVelocity * 19f;
            _heightVelocity += pull * dt;
            _height += _heightVelocity * dt;

            float surge = -0.18f * Mathf.Cos(wave + 0.6f) * effort;
            _core.localPosition = new Vector3(0f, _height, surge);
            _core.localRotation = Quaternion.Euler(-24f * Mathf.Cos(wave) * effort, 0f, 0f);
        }

        /// <summary>Each lump is on its own spring, so the body squashes and trails.</summary>
        private void PoseLumps(float dt)
        {
            Vector3 velocity = (_core.position - _lastCore) / dt;
            Vector3 push = Vector3.ClampMagnitude((velocity - _lastCoreVelocity) / dt, 60f);
            push = _core.InverseTransformDirection(push);
            _lastCore = _core.position;
            _lastCoreVelocity = velocity;

            float stiffness = Mathf.Lerp(240f, 50f, looseness);
            float damping = Mathf.Lerp(14f, 7f, looseness);
            for (int i = 0; i < _lumps.Length; i++)
            {
                Vector3 pull = -_lumpOffset[i] * stiffness - _lumpVelocity[i] * damping
                             - push * ((0.5f + Lumps[i].w) * looseness);
                _lumpVelocity[i] += pull * dt;
                _lumpOffset[i] = Vector3.ClampMagnitude(_lumpOffset[i] + _lumpVelocity[i] * dt, 0.3f);
                _lumps[i].localPosition = (Vector3)Lumps[i] + _lumpOffset[i];
            }
        }
    }
}