using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// Food whose body isn't simply its own Rigidbodies: a character, whose physics only exists while it's knocked down.
    /// Put a component that implements this beside the Organic, and the Organic asks it where the food is, what moves
    /// it, and tells it when it's held. Without one, Organic uses its Center and the Rigidbodies under it (a prop).
    /// </summary>
    public interface IFoodBody
    {
        /// <summary>Where the food is: what a claimant goes to, and reaches for. Every machine.</summary>
        Transform Center { get; }
        /// <summary>The Rigidbody to drag it by, or null while it can't be dragged (standing up, or on a client).</summary>
        Rigidbody DragBody { get; }
        /// <summary>The mass of all of it that moves when dragged (kg).</summary>
        float Mass { get; }
        /// <summary>SERVER, every frame a claimant's tentacles have hold of it: from this point (the claimant's knot).</summary>
        void ServerHeld(Vector3 by);
    }
}
