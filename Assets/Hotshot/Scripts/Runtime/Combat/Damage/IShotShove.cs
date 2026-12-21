using UnityEngine;

namespace Hotshot.Combat
{
    /// <summary>
    /// Something with a Health that a shot shoves its own way (a character: it staggers or goes down), instead of being
    /// pushed like a prop. ImpactPhysics finds it beside the Health of the Hitbox that was hit.
    /// </summary>
    public interface IShotShove
    {
        /// <summary>SERVER: a shot hit this hitbox at a point, shoving this hard (N·s, world, along the shot).</summary>
        void ServerShotShove(Hitbox hitbox, Vector3 impulse, Vector3 point);
    }
}
