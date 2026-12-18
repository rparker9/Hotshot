using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Steering: a pivoting front axle that turns toward controls.Steer at a limited rate, with less lock at speed.
    /// The front wheel mounts must be children of the axle, so they turn with it. Clients turn their copy's axle
    /// from the synced angle.
    /// </summary>
    public sealed partial class VehicleHandling
    {
        [Header("Steering")]
        [Tooltip("The pivoting axle (turntable)")]
        [SerializeField] private Transform axle;
        [Unit("°")] [SerializeField] private float maxSteerAngle = 35f;
        [Tooltip("Degrees per second the axle can turn")]
        [Unit("°/s")] [SerializeField] private float steerSpeed = 200f;

        [Header("Steering: speed-sensitive")]
        [Tooltip("Fraction of max steer angle allowed at High Speed (1 = no reduction)")]
        [Range(0.1f, 1f)][SerializeField] private float steerAtHighSpeed = 0.45f;
        [Tooltip("Speed (m/s) at which steering is reduced to Steer At High Speed")]
        [Unit("m/s")][SerializeField] private float highSpeed = 16f;

        private void Awake()
        {
            if (axle == null)
                Debug.LogError($"[VehicleHandling] '{Vehicle.name}': no Axle assigned, so the front wheels can't steer. " +
                               "Drag the pivoting front axle (the front wheels' parent) into Steering > Axle.", this);
        }
        private void SimulateSteering(in VehicleControls controls, ref VehicleNetState state, float dt)
        {
            // Less lock the faster we go: sharp turns at speed are what flip vehicles.
            float speed01 = Mathf.Clamp01(Mathf.Abs(Vehicle.ForwardSpeed) / Mathf.Max(highSpeed, 0.01f));
            float limit = maxSteerAngle * Mathf.Lerp(1f, steerAtHighSpeed, speed01);
            // A bent side pulls the steering toward it, so the driver has to hold against it.
            float pull = Vehicle.Damage != null ? Vehicle.Damage.SteerPull : 0f;
            float target = Mathf.Clamp(controls.Steer + pull, -1f, 1f) * limit;
            state.SteerAngle = Mathf.MoveTowards(state.SteerAngle, target, steerSpeed * dt);

            // Applied now so the wheels use this step's direction.
            ApplyAngle(state.SteerAngle);
        }

        private void PresentSteering(in VehicleNetState state)
        {
            if (!Vehicle.IsServer)
                ApplyAngle(state.SteerAngle);
        }

        private void ApplyAngle(float degrees)
        {
            if (axle != null)
                axle.localRotation = Quaternion.Euler(0f, degrees, 0f);
        }
    }
}
