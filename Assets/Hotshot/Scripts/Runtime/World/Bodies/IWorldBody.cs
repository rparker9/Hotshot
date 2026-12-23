using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// Anything in the world that can be pushed: a prop, the vehicle, a claimant, a character. Guns and fields talk to
    /// all of them through this one door (found with WorldBodies.Of), and each body decides what a push does to it.
    /// Claimants and characters keep their own body systems behind it.
    /// </summary>
    public interface IWorldBody
    {
        /// <summary>The mass of all of it (kg). Every machine.</summary>
        float Mass { get; }

        /// <summary>Its middle (world): what a field pulls it by. Every machine.</summary>
        Vector3 Center { get; }

        /// <summary>Seated inside a vehicle, which takes everything instead (elements don't reach it). Every machine.</summary>
        bool IsInside => false;

        /// <summary>SERVER: how fast it's moving (world, m/s), all of it together.</summary>
        Vector3 Velocity { get; }

        /// <summary>
        /// SERVER: push it at a point (world). The mode says what the push is measured in:
        ///  - Impulse (N·s) and Force (N): heavier things move less. Force is for every physics step.
        ///  - VelocityChange (m/s) and Acceleration (m/s²): mass doesn't matter. Acceleration is for every physics step.
        /// </summary>
        /// <param name="knockDown">However weak the push: a character goes down, a claimant loses its holds (a blast).
        /// Without it they only do when pushed hard enough (PushMeter). Props and vehicles ignore it.</param>
        void ServerPush(Vector3 push, Vector3 point, ForceMode mode, bool knockDown = false);

        /// <summary>
        /// SERVER: turn faster by this (world, rad/s) about its middle, whatever it weighs. Only what's loose turns: a
        /// character that's down, not one standing; a claimant's knot never does.
        /// </summary>
        void ServerSpin(Vector3 change);

        /// <summary>
        /// SERVER: it loses control of itself for this long (StunTimer: a longer stun replaces a shorter one, they don't
        /// add up). It can still be pushed. A character goes limp, a claimant lets go of everything, a vehicle ignores its
        /// driver; a prop has no control to lose.
        /// </summary>
        void ServerStun(float seconds);
    }
}
