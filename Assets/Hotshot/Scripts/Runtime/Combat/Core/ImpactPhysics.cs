using UnityEngine;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>
    /// SERVER: a shot shoves what it hit. A character (a Hitbox whose Health has an IShotShove beside it) takes the
    /// weapon's Character Impulse its own way: it staggers or goes down. Anything else with a body (IWorldBody) takes
    /// Impact Impulse as a push. The ground and walls don't have one.
    /// </summary>
    public static class ImpactPhysics
    {
        /// <param name="impulse">N·s for props and vehicles. Speed change = impulse / mass.</param>
        /// <param name="characterImpulse">N·s for characters (the weapon's stopping power, falloff already applied).</param>
        public static void Push(Collider collider, Vector3 point, Vector3 direction, float impulse, float characterImpulse)
        {
            if (collider != null && collider.TryGetComponent(out Hitbox hitbox) && hitbox.Owner != null
                && hitbox.Owner.TryGetComponent(out IShotShove shoved))
            {
                if (characterImpulse > 0f && hitbox.Owner.DamagedByPlayers)   // no friendly fire, no friendly shoves
                    shoved.ServerShotShove(hitbox, direction * characterImpulse, point);
                return;
            }
            if (impulse <= 0f) return;
            WorldBodies.Of(collider)?.ServerPush(direction * impulse, point, ForceMode.Impulse);
        }
    }
}
