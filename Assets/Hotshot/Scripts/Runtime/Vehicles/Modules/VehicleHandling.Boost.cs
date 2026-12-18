using Hotshot.Core;
using UnityEngine;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Boost (controls.Boost): a nitro tank. Held while there's nitro, it pushes the vehicle along its nose at Boost
    /// Acceleration, up to Boost Top Speed, even from a dead stop, and drains the tank (a full one lasts Tank
    /// Duration). Empty, it cuts out until you let go. Not boosting, the tank refills on its own after Refill Delay
    /// (empty to full in Refill Time).
    ///  - On the ground the nose follows the road, so it pushes along it; in the air it pushes along the nose too
    ///    (air control steers it), at Air Boost of the strength.
    ///  - The push goes on the body, not through the wheels (no wheelspin at a standstill), as an acceleration, so
    ///    it's the same for any mass.
    /// VehicleNetState.Nitro and Boosting tell every machine (HUD, flames, sound, camera later).
    /// </summary>
    public sealed partial class VehicleHandling
    {
        [Header("Boost")]
        [Tooltip("How hard boost pushes (m/s²). Higher = a faster launch from a stop.")]
        [Unit("m/s²")][SerializeField, Min(0f)] private float boostAcceleration = 12f;
        [Tooltip("Boost stops adding speed above this (m/s). Should be above the engine's Max Forward Speed, or " +
                 "boost only helps below it.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float boostTopSpeed = 28f;
        [Tooltip("Share of the push in the air (0 = none, 1 = as on the ground).")]
        [SerializeField, Range(0f, 1f)] private float airBoost = 0.5f;
        [Tooltip("How long a full tank lasts while held (s).")]
        [Unit("s")][SerializeField, Min(0.1f)] private float tankDuration = 3f;
        [Tooltip("How long after boosting the tank starts refilling (s).")]
        [Unit("s")][SerializeField, Min(0f)] private float refillDelay = 1.5f;
        [Tooltip("How long the tank takes to refill from empty to full (s), once it's refilling.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float refillTime = 6f;

        private float _nitro = 1f;      // 0..1
        private float _sinceBoost;      // s since boost last pushed
        private bool _boostSpent;       // the tank emptied while held: no boost until it's let go
        private bool _checkedBoost;

        /// <summary>SERVER: the tank, 0 (empty) .. 1 (full). Every machine: VehicleNetState.Nitro.</summary>
        public float Nitro => _nitro;

        /// <summary>SERVER: boost pushed this step. Every machine: VehicleNetState.Boosting.</summary>
        public bool IsBoosting { get; private set; }

        private void SimulateBoost(in VehicleControls controls, ref VehicleNetState state, float dt)
        {
            CheckBoostSetup();

            if (!controls.Boost) _boostSpent = false;
            IsBoosting = controls.Boost && !_boostSpent && _nitro > 0f;

            if (IsBoosting)
            {
                _nitro = Mathf.Max(0f, _nitro - dt / tankDuration);
                if (_nitro <= 0f) _boostSpent = true;
                _sinceBoost = 0f;
                Push(dt);
            }
            else
            {
                _sinceBoost += dt;
                if (_sinceBoost >= refillDelay) _nitro = Mathf.Min(1f, _nitro + dt / refillTime);
            }

            state.Nitro = Mathf.Round(_nitro * 100f) / 100f;
            state.Boosting = IsBoosting;
        }

        /// <summary>Along the nose, eased off at Boost Top Speed so one step never pushes past it.</summary>
        private void Push(float dt)
        {
            Rigidbody body = Vehicle.Body;
            Vector3 nose = Vehicle.transform.forward;
            float speed = Vector3.Dot(body.linearVelocity, nose);
            if (speed >= boostTopSpeed) return;

            float strength = GroundedWheels() > 0 ? 1f : airBoost;
            float push = Mathf.Min(boostAcceleration * strength, (boostTopSpeed - speed) / dt);
            body.AddForce(nose * push, ForceMode.Acceleration);
        }

        private void CheckBoostSetup()
        {
            if (_checkedBoost) return;
            _checkedBoost = true;
            if (boostTopSpeed <= maxForwardSpeed)
                Debug.LogWarning($"[VehicleHandling] '{Vehicle.name}': Boost Top Speed ({boostTopSpeed} m/s) isn't above " +
                                 $"Max Forward Speed ({maxForwardSpeed} m/s), so boost only helps below the engine's top speed.", this);
        }
    }
}
