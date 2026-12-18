using UnityEngine;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// How the vehicle drives: one module for the whole handling model, each part in its own file.
    ///   Steering (VehicleHandling.Steering.cs)  turns the front axle, less lock at speed, damage pulls it.
    ///   Power    (VehicleHandling.Power.cs)     engine force, split across the driven wheels.
    ///   Brakes   (VehicleHandling.Brakes.cs)    brake, handbrake slide, park.
    ///   Drift    (VehicleHandling.Drift.cs)     the drift button.
    ///   Boost    (VehicleHandling.Boost.cs)     each press: a burst of speed along the nose, from a nitro tank.
    ///   Jump     (VehicleHandling.Jump.cs)      hold to charge (squat), let go to jump.
    ///   Air      (VehicleHandling.Air.cs)       in the air: W/S pitch, A/D turn, levelling.
    ///
    /// They run in that order every physics step (Simulate, below), before the wheels apply their forces: each
    /// reads what the ones before it decided. The wheels, lights, audio and tyre marks stay separate modules.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class VehicleHandling : VehicleModule
    {
        public override int Order => VehicleModuleOrder.Handling;

        /// <summary>SERVER, every physics step: the handling model, in order.</summary>
        public override void Simulate(in VehicleControls controls, ref VehicleNetState state, float dt)
        {
            SimulateSteering(controls, ref state, dt);   // the axle's angle, applied now for the wheels
            SimulatePower(controls, dt);                 // drive force per wheel (cut while braking)
            SimulateBrakes(controls, ref state, dt);     // brake, handbrake, park
            SimulateDrift(controls, dt);                 // grip, yaw and travel while drifting
            SimulateBoost(controls, ref state, dt);      // nitro bursts, tank refill
            SimulateJump(controls, dt);                  // charge, squat, jump on letting go
            SimulateAir(controls, ref state, dt);        // airborne: keys turn it, unheld spin settles
        }

        /// <summary>EVERY MACHINE, every frame: clients turn their copy's axle.</summary>
        public override void Present(in VehicleNetState state, float dt) => PresentSteering(state);
    }
}
