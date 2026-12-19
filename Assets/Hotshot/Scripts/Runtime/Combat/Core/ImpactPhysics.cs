using UnityEngine;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>SERVER: a shot shoves whatever body it hit (IWorldBody). The ground and walls don't have one.</summary>
    public static class ImpactPhysics
    {
        /// <param name="impulse">N·s. Speed change = impulse / mass.</param>
        public static void Push(Collider collider, Vector3 point, Vector3 direction, float impulse)
        {
            if (impulse <= 0f) return;
            WorldBodies.Of(collider)?.ServerPush(direction * impulse, point, ForceMode.Impulse);
        }
    }
}
