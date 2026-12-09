using UnityEngine;
using Hotshot.Cargo;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Decides what the claimant does: when to leap, and how it goes after the cargo. ClaimantMotor does it.
    /// Leave it unticked: the motor switches it on, on the server only.
    /// </summary>
    [RequireComponent(typeof(ClaimantMotor))]
    public sealed class ClaimantMind : MonoBehaviour
    {
        [Header("Leaping")]
        [Tooltip("Runs beside the vehicle this long before leaping.")]
        [Unit("s")][SerializeField, Min(0f)] private float leapAfter = 3f;
        [Tooltip("Only leaps while running faster than this.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float leapAboveSpeed = 5f;

        [Header("Stealing")]
        [Tooltip("Drawn: how long it takes to undo every strap.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float carefulTime = 14f;
        [Tooltip("Desperate: how long it takes to tear the cargo free.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float snatchTime = 2.4f;

        [Header("Readout (changing these does nothing)")]
        [SerializeField] private ClaimantState state;
        [SerializeField] private ClaimantMood mood;
        [SerializeField, Range(0f, 1f)] private float strain;

        private ClaimantMotor _motor;
        private ClaimantState _before;
        private float _waited;

        private void Awake() => _motor = GetComponent<ClaimantMotor>();

        private void Update()
        {
            state = _motor.State;
            mood = _motor.Mood;
            strain = _motor.Strain;

            if (state == ClaimantState.Thrown && _before != ClaimantState.Thrown) ShakenOff();
            _before = state;

            if (state == ClaimantState.Running) WaitToLeap();
            else _waited = 0f;

            if (state == ClaimantState.Clinging) Steal();
        }

        private void WaitToLeap()
        {
            _waited = _motor.Velocity.magnitude > leapAboveSpeed ? _waited + Time.deltaTime : 0f;

            // If it isn't beside the vehicle yet, ServerTryLeap refuses and it tries again next frame.
            if (_waited >= leapAfter) _motor.ServerTryLeap();
        }

        private void Steal()
        {
            CargoLoad cargo = _motor.Cargo;
            if (cargo == null || cargo.State != CargoState.Strapped) return;   // missing (reported), held, or in the air

            cargo.ServerUndo(Time.deltaTime / (_motor.Mood == ClaimantMood.Desperate ? snatchTime : carefulTime));
            if (cargo.Undone < 1f) return;
            cargo.ServerTake();
            _motor.ServerSetMood(ClaimantMood.Carrying);
        }

        /// <summary>
        /// Drops the cargo if it had it. For now it comes back desperate after a careful try, and careful after
        /// any other. Step 6 replaces this: running out of patience with someone is what makes it desperate.
        /// </summary>
        private void ShakenOff()
        {
            if (_motor.Cargo != null) _motor.Cargo.ServerDrop();
            _motor.ServerSetMood(_motor.Mood == ClaimantMood.Drawn ? ClaimantMood.Desperate : ClaimantMood.Drawn);
        }
    }
}