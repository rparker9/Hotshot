using Hotshot.Core;
using UnityEngine;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Boost (controls.Boost): bursts from a nitro tank. Each press costs Burst Cost of the tank (refused if there
    /// isn't that much left) and fires a burst along the nose: an instant Burst Kick, then Burst Acceleration for
    /// Burst Duration. Pressing again mid-burst spends more and starts a fresh burst. Nothing else to hold: no
    /// throttle needed, on the ground or in the air (air control aims it), from a dead stop.
    ///  - Bursts never push past Boost Top Speed along the nose.
    ///  - Not bursting, the tank refills on its own after Refill Delay (empty to full in Refill Time).
    ///  - The push goes on the body, not through the wheels, as a speed change, so it's the same for any mass.
    /// VehicleNetState.Nitro and Boosting tell every machine (HUD, flames, sound, camera later).
    /// </summary>
    public sealed partial class VehicleHandling
    {
        [Header("Boost")]
        [Tooltip("Share of the tank one burst costs. 0.34: three bursts from a full tank.")]
        [SerializeField, Range(0.01f, 1f)] private float burstCost = 0.34f;
        [Tooltip("How long one burst keeps pushing (s).")]
        [Unit("s")][SerializeField, Min(0f)] private float burstDuration = 1.5f;
        [Tooltip("Speed added at once when a burst fires (m/s): the punch.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float burstKick = 6f;
        [Tooltip("Push for the rest of the burst (m/s²).")]
        [Unit("m/s²")][SerializeField, Min(0f)] private float burstAcceleration = 10f;
        [Tooltip("Bursts stop adding speed along the nose above this (m/s). Should be above the engine's Max " +
                 "Forward Speed, or boost only helps below it.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float boostTopSpeed = 28f;
        [Tooltip("How long after the last burst ends the tank starts refilling (s).")]
        [Unit("s")][SerializeField, Min(0f)] private float refillDelay = 1.5f;
        [Tooltip("How long the tank takes to refill from empty to full (s), once it's refilling.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float refillTime = 6f;

        private float _nitro = 1f;     // 0..1
        private float _burstLeft;      // s of the current burst still to push
        private float _sinceBurst;     // s since the last burst ended
        private bool _boostWasHeld;
        private bool _checkedBoost;

        /// <summary>SERVER: the tank, 0 (empty) .. 1 (full). Every machine: VehicleNetState.Nitro.</summary>
        public float Nitro => _nitro;

        /// <summary>SERVER: a burst is pushing. Every machine: VehicleNetState.Boosting.</summary>
        public bool IsBoosting => _burstLeft > 0f;

        private void SimulateBoost(in VehicleControls controls, ref VehicleNetState state, float dt)
        {
            CheckBoostSetup();

            bool pressed = controls.Boost && !_boostWasHeld;
            _boostWasHeld = controls.Boost;
            if (pressed && _nitro >= burstCost - 0.001f) Fire();

            if (IsBoosting)
            {
                _burstLeft -= dt;
                _sinceBurst = 0f;
                Push(burstAcceleration * dt);
            }
            else
            {
                _sinceBurst += dt;
                if (_sinceBurst >= refillDelay) _nitro = Mathf.Min(1f, _nitro + dt / refillTime);
            }

            state.Nitro = Mathf.Round(_nitro * 100f) / 100f;
            state.Boosting = IsBoosting;
        }

        private void Fire()
        {
            _nitro = Mathf.Max(0f, _nitro - burstCost);
            _burstLeft = burstDuration;
            Push(burstKick);
        }

        /// <summary>Add this much speed (m/s) along the nose, never past Boost Top Speed.</summary>
        private void Push(float speedGain)
        {
            Rigidbody body = Vehicle.Body;
            Vector3 nose = Vehicle.transform.forward;
            float room = boostTopSpeed - Vector3.Dot(body.linearVelocity, nose);
            if (room <= 0f) return;
            body.AddForce(nose * Mathf.Min(speedGain, room), ForceMode.VelocityChange);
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
