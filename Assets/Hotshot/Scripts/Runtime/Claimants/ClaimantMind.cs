using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Decides what the claimant does; ClaimantMotor does it. For now it only decides when to leap.
    /// </summary>
    [RequireComponent(typeof(ClaimantMotor))]
    public sealed class ClaimantMind : MonoBehaviour
    {
        [Tooltip("Runs beside the vehicle this long before leaping.")]
        [Unit("s")][SerializeField, Min(0f)] private float leapAfter = 3f;
        [Tooltip("Only leaps while running faster than this.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float leapAboveSpeed = 5f;

        [Header("Readout (changing these does nothing)")]
        [SerializeField] private ClaimantState state;
        [SerializeField, Range(0f, 1f)] private float strain;

        private ClaimantMotor _motor;
        private float _waited;

        private void Awake() => _motor = GetComponent<ClaimantMotor>();

        private void Update()
        {
            state = _motor.State;
            strain = _motor.Strain;

            bool running = _motor.State == ClaimantState.Running && _motor.Velocity.magnitude > leapAboveSpeed;
            _waited = running ? _waited + Time.deltaTime : 0f;

            // If it isn't beside the vehicle yet, TryLeap refuses and it tries again next frame.
            if (_waited >= leapAfter) _motor.ServerTryLeap();
        }
    }
}