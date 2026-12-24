using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// A body a spear (the Longinus) can do more with than stick in: carry it off, nail it down, or pin others to it. Each says which
    /// by what it answers; what it leaves out, it can't. A body without this at all only gets the spear stuck in it.
    /// </summary>
    public interface ISpearable : IWorldBody
    {
        /// <summary>
        /// SERVER: run through by a spear here and dragged off at this velocity: the part to hold it by. Null: it can't be
        /// carried, and the spear only sticks in it (a big claimant, a vehicle).
        /// </summary>
        Rigidbody ServerSkewer(Collider hit, Vector3 velocity) => null;

        /// <summary>
        /// SERVER, every physics step a spear holds it: it can't get up, and what it's slammed into doesn't hurt it.
        /// </summary>
        /// <param name="pinned">Stuck to something, not still being dragged along: the living struggle.</param>
        /// <param name="on">What it's pinned to, if that moves (a vehicle): it's shown riding on that.</param>
        void ServerHeld(bool pinned, Rigidbody on = null) { }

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
    }
}
