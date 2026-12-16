using UnityEngine;

namespace Hotshot.Combat
{
    /// <summary>
    /// Something an explosion throws: put it beside the Health on a character or creature (CharacterRagdoll,
    /// ClaimantMass). ProjectileSystem finds it through the Health of each hitbox in the blast and works out the
    /// launch; the receiver decides what being thrown means for it (a knockdown, its holds torn off...).
    /// </summary>
    public interface IBlastReceiver
    {
        /// <summary>SERVER: caught in a blast at center, thrown at this velocity (m/s, added).</summary>
        void ServerBlast(Vector3 center, Vector3 launch);
    }
}
