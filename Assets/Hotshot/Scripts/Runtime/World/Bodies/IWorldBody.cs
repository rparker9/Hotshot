using System.Collections.Generic;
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

        /// <summary>
        /// SERVER, in a physics step: frozen solid, or thawed (Elements says when). Frozen, it's stiff in the pose it's in, it
        /// slides, and it has no control of itself: a character falls like a statue, a claimant lets go of everything. A
        /// vehicle's tyres lose their grip.
        /// </summary>
        void ServerSetFrozen(bool frozen);

        /// <summary>
        /// SERVER: run through by a spear here and dragged off at this velocity: the part to hold it by. Null: it can't be
        /// carried, and the spear only sticks in it (a claimant, a vehicle).
        /// </summary>
        Rigidbody ServerSkewer(Collider hit, Vector3 velocity) => null;

        /// <summary>
        /// SERVER, every physics step a spear holds it: it can't get up, and what it's slammed into doesn't hurt it.
        /// </summary>
        /// <param name="pinned">Stuck to something, not still being dragged along: the living struggle.</param>
        /// <param name="on">What it's pinned to, if that moves (a vehicle): it's shown riding on that.</param>
        /// <returns>How many times its player has tried to break free since the last step.</returns>
        int ServerHeld(bool pinned, Rigidbody on = null) => 0;

        /// <summary>SERVER: others can be pinned to it, by this Rigidbody (a vehicle). Null: a spear doesn't pin anything to it.</summary>
        Rigidbody PinsTo => null;

        /// <summary>SERVER: ServerNail would take: this part can be nailed there.</summary>
        /// <param name="from">Where the spear went in.</param>
        /// <param name="to">The solid thing behind it.</param>
        bool CanNail(Collider hit, Vector3 from, Vector3 to) => false;

        /// <summary>
        /// SERVER: it isn't carried off, but the part that was hit is nailed to what's right behind it (a claimant's tentacle, or
        /// one too heavy to carry). Null: that can't be nailed.
        /// </summary>
        /// <param name="wall">What's behind it: solid ground, or something with PinsTo, which it then rides on.</param>
        /// <param name="strength">N: a harder pull tears it out. A claimant's body scales it by its size; its tentacles tear off instead.</param>
        INail ServerNail(Collider hit, Vector3 from, in RaycastHit wall, float strength) => null;

        /// <summary>
        /// SERVER: it's full of superheat (Elements.Critical.cs). True = it uses the heat itself (a vehicle: a burst of boost)
        /// and doesn't explode.
        /// </summary>
        bool ServerTakeOvercharge() => false;

        /// <summary>Too big for havoc to throw (Elements.Havoc.cs): it's only shoved about (a vehicle).</summary>
        bool TooBigToThrow => false;

        /// <summary>It works out its own damage from hitting things (a character, a vehicle), so whatever throws it doesn't.</summary>
        bool HurtsItselfCrashing => false;

        /// <summary>The only parts that ice over, for something too big to freeze solid (a vehicle's tyres). Null: all of it.</summary>
        IReadOnlyList<Transform> IcedParts => null;
    }
}
