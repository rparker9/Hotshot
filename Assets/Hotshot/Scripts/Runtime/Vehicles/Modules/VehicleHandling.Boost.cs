using Hotshot.Core;
using UnityEngine;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Boost (controls.Boost): a trigger, not a pedal. Each press costs Burst Cost of the nitro tank (refused if
    /// there isn't that much left) and adds Burst Speed along the nose, spread over Burst Time so it lands as a
    /// punch. That's all: holding Q does nothing more, and another burst needs another press. The extra speed then
    /// fades on its own, like letting off the gas (with W held, the engine still stops pushing above its top
    /// speed). Works on the ground or in the air (air control aims it), from a dead stop, without the throttle.
    ///  - A burst never adds speed past Boost Top Speed along the nose.
    ///  - The tank refills on its own after Refill Delay (empty to full in Refill Time).
    ///  - The push goes on the body, not through the wheels, as a speed change, so it's the same for any mass.
    /// VehicleNetState.Nitro, Boosting (true for the Burst Time) and Bursts (counts every burst, for flames and the
    /// camera punch) tell every machine.
    /// </summary>
    public sealed partial class VehicleHandling
    {
        [Header("Boost")]
        [Tooltip("Share of the tank one burst costs. 0.34: three bursts from a full tank.")]
        [SerializeField, Range(0.01f, 1f)] private float burstCost = 0.34f;
        [Tooltip("Speed one burst adds along the nose (m/s).")]
        [Unit("m/s")][SerializeField, Min(0f)] private float burstSpeed = 12f;
        [Tooltip("How long the burst takes to add its speed (s): a few steps feels like a punch; 0 = instant.")]
        [Unit("s")][SerializeField, Min(0f)] private float burstTime = 0.15f;
        [Tooltip("A burst never adds speed along the nose above this (m/s). Should be above the engine's Max " +
                 "Forward Speed, or boost only helps below it.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float boostTopSpeed = 28f;
        [Tooltip("How long after a burst the tank starts refilling (s).")]
        [Unit("s")][SerializeField, Min(0f)] private float refillDelay = 1.5f;
        [Tooltip("How long the tank takes to refill from empty to full (s), once it's refilling.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float refillTime = 6f;

        private float _nitro = 1f;     // 0..1
        private float _burstLeft;      // s of the current burst still to add
        private float _sinceBurst;     // s since the last burst ended
        private bool _boostWasHeld;
        private bool _checkedBoost;
        private byte _bursts;          // counts up every burst (wraps): VehicleNetState.Bursts

        /// <summary>SERVER: the tank, 0 (empty) .. 1 (full). Every machine: VehicleNetState.Nitro.</summary>
        public float Nitro => _nitro;

        /// <summary>SERVER: a burst is adding its speed. Every machine: VehicleNetState.Boosting.</summary>
        public bool IsBoosting => _burstLeft > 0f;

        private void SimulateBoost(in VehicleControls controls, ref VehicleNetState state, float dt)
        {
            CheckBoostSetup();

            bool pressed = controls.Boost && !_boostWasHeld;   // only the press counts, never the hold
            _boostWasHeld = controls.Boost;
            if (pressed && _nitro >= burstCost - 0.001f) Fire(dt, burstCost);

            if (IsBoosting)
            {
                float step = Mathf.Min(dt, _burstLeft);
                _burstLeft -= dt;
                Push(burstSpeed * step / burstTime);
                _sinceBurst = 0f;
            }
            else
            {
                _sinceBurst += dt;
                if (_sinceBurst >= refillDelay) _nitro = Mathf.Min(1f, _nitro + dt / refillTime);
            }

            state.Nitro = Mathf.Round(_nitro * 100f) / 100f;
            state.Boosting = IsBoosting;
            state.Bursts = _bursts;
        }

        /// <summary>SERVER: a burst that costs no nitro, whoever is driving or nobody (heat: Vehicle.ServerTakeOvercharge).</summary>
        public void ServerFreeBurst() => Fire(Time.fixedDeltaTime, cost: 0f);

        private void Fire(float dt, float cost)
        {
            _bursts++;
            _nitro = Mathf.Max(0f, _nitro - cost);
            if (burstTime <= dt)
            {
                Push(burstSpeed);          // instant
                _burstLeft = 0f;
                _sinceBurst = 0f;
            }
            else _burstLeft = burstTime;   // added over the next steps (SimulateBoost)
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
