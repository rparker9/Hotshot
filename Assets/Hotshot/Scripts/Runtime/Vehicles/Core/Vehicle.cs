using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.World;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Core of a wheeled vehicle. SERVER-AUTHORITATIVE.
    ///
    /// Owns the Rigidbody, the synced state and the physics step. All behaviour lives in
    /// VehicleModules (steering, power, brakes, wheels...) found on this object and its children.
    /// Each physics step the server:
    ///   1. asks the control source for VehicleControls (none = parked)
    ///   2. runs every module's Simulate, in Order
    ///   3. syncs VehicleNetState and refreshes Telemetry / raises events
    /// Every frame, on every machine, modules Present (visuals) from the synced state.
    ///
    /// Requires: NetworkObject + Rigidbody + NetworkTransform (Server authority, position + rotation).
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody))]
    public sealed partial class Vehicle : NetBehaviour, IWorldBody
    {
        [Header("Body")]
        [Tooltip("Center of mass relative to the vehicle root in meters. Lower = harder to tip.")]
        [SerializeField] private Vector3 centerOfMass = new Vector3(0f, 0.2f, 0f);
        [Tooltip("Fastest it can spin (radians per second). Lower = drifts and crashes spin out less wildly.")]
        [Unit("Rad/s")][SerializeField] private float maxAngularVelocity = 5f;

        [Tooltip("How much grip the tyres keep while iced over (Elements): 0.25 = a quarter. Lower = more helpless on ice.")]
        [SerializeField, Range(0f, 1f)] private float icedGrip = 0.25f;

        [Header("Events")]
        [Tooltip("Collisions at least this fast (m/s) raise Impacted: sounds, damage and dents. " +
                 "Lower = softer knocks count, such as each landing of a roll.")]
        [Unit("m/s")][SerializeField] private float impactSpeedThreshold = 3f;

        [Tooltip("Tilt (degrees) that counts as tipped over")]
        [Unit("°")][SerializeField] private float tipAngle = 60f;

        [Tooltip("Below this speed (m/s) with throttle applied, the vehicle counts as stuck")]
        [Unit("m/s")][SerializeField] private float stuckSpeed = 0.05f;

        // ---- Events (SERVER only) ----
        /// <summary>
        /// Hit something at or above impactSpeedThreshold.
        /// </summary>
        public event Action<VehicleImpact> Impacted;

        /// <summary>
        /// EVERY MACHINE: a collision at or above impactSpeedThreshold (contact point, speed), relayed from the server.
        /// For sounds and effects only; gameplay uses the server's Impacted.
        /// </summary>
        public event Action<Vector3, float> ImpactSeen;

        /// <summary>
        /// Tilted past tipAngle.
        /// </summary>
        public event Action Tipped;

        /// <summary>
        /// Back below tipAngle after tipping.
        /// </summary>
        public event Action Righted;

        // ---- Read-only state ----
        public Rigidbody Body => _rb;
        public float Mass => _rb.mass;
        public Vector3 Center => _rb.worldCenterOfMass;
        public Vector3 Velocity => _rb.linearVelocity;
        public IReadOnlyList<VehicleWheel> Wheels => _wheels;

        /// <summary>
        /// Health, zones and dents (every machine reads it; the server writes it). Set before modules bind,
        /// so they can use it in OnBind.
        /// </summary>
        public VehicleDamage Damage { get; private set; }

        /// <summary>
        /// Server: refreshed every physics step.
        /// </summary>
        public VehicleTelemetry Telemetry { get; private set; }

        /// <summary>
        /// Synced visual state (steer angle, brake...).
        /// </summary>
        public VehicleNetState State => IsServer ? _working : _netState.Value;

        /// <summary>
        /// Share of the vehicle's mass each wheel is responsible for stopping.
        /// </summary>
        public float MassPerWheel => _rb.mass / Mathf.Max(1, _wheels.Count);
        public float ForwardSpeed => Vector3.Dot(_rb.linearVelocity, transform.forward);

        /// <summary>
        /// Server: something is driving (a seated driver, an AI). False = parked.
        /// </summary>
        public bool HasControlSource => _controlSource != null;

        private readonly NetworkVariable<VehicleNetState> _netState = new(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private Rigidbody _rb;
        private readonly List<VehicleModule> _modules = new();
        private readonly List<VehicleWheel> _wheels = new();
        private IVehicleControlSource _controlSource;
        private VehicleControls _lastControls = VehicleControls.Parked;
        private VehicleNetState _working;
        private bool _tipped;
        private StunTimer _stun;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _rb.centerOfMass = centerOfMass;
            _rb.maxAngularVelocity = maxAngularVelocity;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;

            Damage = GetComponent<VehicleDamage>();
            if (Damage == null)
                Debug.LogError($"[Vehicle] {name}: no VehicleDamage, so it can't be damaged and damage effects are off.", this);

            CollectModules();
        }

        private VehicleDebugSubject _debug;

        public override void OnNetworkSpawn()
        {
            _rb.isKinematic = !IsServer;
            _debug = new VehicleDebugSubject(this);
            DebugSubjects.Add(this, _debug);   // the debug overlay (F3)
            if (IsServer) _working = _netState.Value;

            if (IsServer && !VehicleSpawn.HasSpawnFor(this))
                Debug.LogWarning($"[Vehicle] {name}: no VehicleSpawn places this vehicle, so it starts wherever it sits in the scene. " +
                                 "Add a VehicleSpawn under the PlayerSpawn and assign this vehicle.", this);
        }

        private void FixedUpdate()
        {
            if (!IsSpawned || !IsServer) return;

            float dt = Time.fixedDeltaTime;
            _lastControls = _controlSource == null ? VehicleControls.Parked
                          : IsStunned ? default   // no gas, no brake, wheels straight: it rolls on
                          : _controlSource.GetControls();

            foreach (var module in _modules)
                module.Simulate(in _lastControls, ref _working, dt);

            // Motion for camera effects on every machine. Rounded so it only resyncs when it really changes.
            _working.ForwardSpeed = Mathf.Round(ForwardSpeed * 10f) / 10f;
            _working.YawRate = Mathf.Round(Vector3.Dot(_rb.angularVelocity, transform.up) * Mathf.Rad2Deg * 2f) / 2f;

            if (!_working.Equals(_netState.Value))
                _netState.Value = _working;

            UpdateTelemetry();
            if (Damage != null) Damage.ServerCrumple(dt);
            RememberMotion();
        }

        private void LateUpdate()
        {
            if (!IsSpawned) return;
            UpdateDebugRequest();

            VehicleNetState state = State;
            float dt = Time.deltaTime;

            foreach (var module in _modules)
                module.Present(in state, dt);
        }

        // ============================================================
        // SERVER API
        // ============================================================

        /// <summary>
        /// Hand control to a source (a driver, an AI). Replaces any current source.
        /// </summary>
        public void ServerSetControlSource(IVehicleControlSource source)
        {
            if (!RequireServer()) return;
            _controlSource = source;
        }

        /// <summary>
        /// Remove a source, if it's the current one. The vehicle parks (brake on).
        /// </summary>
        public void ServerClearControlSource(IVehicleControlSource source)
        {
            if (!RequireServer()) return;
            if (_controlSource != source) return;
            _controlSource = null;
        }

        /// <summary>
        /// Push or pull the vehicle at a world point: shots, blasts, fields (IWorldBody). Its tyres resist as usual.
        /// </summary>
        public void ServerPush(Vector3 push, Vector3 point, ForceMode mode, bool knockDown = false)
        {
            if (!RequireServer()) return;
            _rb.AddForceAtPosition(WorldBodies.VelocityChange(push, mode, Mass) * Mass, point, ForceMode.Impulse);
        }

        /// <summary>SERVER: turn faster by this (IWorldBody), up to Max Angular Velocity.</summary>
        public void ServerSpin(Vector3 change)
        {
            if (!RequireServer()) return;
            _rb.AddTorque(change, ForceMode.VelocityChange);
        }

        /// <summary>
        /// SERVER: it ignores whoever is driving for this long and rolls on: no gas, brake, steering, jump, boost or air
        /// control, and it doesn't right itself in the air. Parked, or with nobody driving, its brake stays on.
        /// </summary>
        public void ServerStun(float seconds)
        {
            if (!RequireServer()) return;
            _stun.Stun(seconds);
        }

        public bool TooBigToThrow => true;
        /// <summary>What a spear carries into it is pinned to it, and rides along.</summary>
        public Rigidbody PinsTo => _rb;
        /// <summary>VehicleDamage does (Impacted).</summary>
        public bool HurtsItselfCrashing => true;

        /// <summary>SERVER: superheated: it doesn't explode, the heat goes into the engine as a free burst of boost.</summary>
        public bool ServerTakeOvercharge()
        {
            if (!RequireServer()) return true;
            foreach (VehicleModule module in _modules)
                if (module is VehicleHandling handling)
                {
                    handling.ServerFreeBurst();
                    return true;
                }
            Debug.LogError($"[Vehicle] {name}: no VehicleHandling, so superheating it gives no boost. Add one.", this);
            return true;
        }

        /// <summary>SERVER: too big to freeze solid: its tyres ice over, and it can still be driven, with less grip.</summary>
        public void ServerSetFrozen(bool frozen)
        {
            if (!RequireServer()) return;
            _iced = frozen;
        }

        /// <summary>Every machine: what ices over (its wheels).</summary>
        public IReadOnlyList<Transform> IcedParts
        {
            get
            {
                if (_icedParts.Count == 0)
                    foreach (VehicleWheel wheel in _wheels)
                        if (wheel.Visual != null) _icedParts.Add(wheel.Visual);
                return _icedParts;
            }
        }

        /// <summary>SERVER: the share of their grip the tyres have (1 unless iced).</summary>
        public float TyreGrip => _iced ? icedGrip : 1f;

        private bool _iced;
        private readonly List<Transform> _icedParts = new();

        /// <summary>SERVER: stunned right now. Always false elsewhere.</summary>
        public bool IsStunned => _stun.IsOn;

        /// <summary>
        /// First module of a type, e.g. GetModule&lt;VehicleHandling&gt;(). Null if absent.
        /// </summary>
        public T GetModule<T>() where T : VehicleModule
        {
            foreach (var module in _modules)
                if (module is T match) return match;
            return null;
        }

        // ============================================================
        // INTERNALS
        // ============================================================

        private void CollectModules()
        {
            _modules.Clear();
            _modules.AddRange(GetComponentsInChildren<VehicleModule>(true));

            // Stable sort by Order (keeps hierarchy order for equal Order, e.g. the four wheels).
            for (int i = 0; i < _modules.Count; i++) _modules[i].SortIndex = i;
            _modules.Sort((a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.SortIndex.CompareTo(b.SortIndex));

            _wheels.Clear();
            foreach (var module in _modules)
            {
                module.Bind(this);
                if (module is VehicleWheel wheel) _wheels.Add(wheel);
            }
        }

        private void UpdateTelemetry()
        {
            int grounded = 0;
            foreach (var wheel in _wheels)
                if (wheel.IsGrounded) grounded++;

            float tilt = Vector3.Angle(transform.up, Vector3.up);
            Vector3 velocity = _rb.linearVelocity;

            Telemetry = new VehicleTelemetry
            {
                Velocity = velocity,
                ForwardSpeed = ForwardSpeed,
                TiltAngle = tilt,
                WheelsGrounded = grounded,
                WheelCount = _wheels.Count,
                IsStuck = Mathf.Abs(_lastControls.Throttle) > 0.1f
                          && grounded == _wheels.Count
                          && velocity.sqrMagnitude < stuckSpeed * stuckSpeed
            };

            UpdateDebugBroadcast();

            // Tipping, with 10° of hysteresis so it doesn't flicker at the threshold.
            if (!_tipped && tilt > tipAngle)
            {
                _tipped = true;
                Tipped?.Invoke();
            }
            else if (_tipped && tilt < tipAngle - 10f)
            {
                _tipped = false;
                Righted?.Invoke();
            }
        }
    }
}