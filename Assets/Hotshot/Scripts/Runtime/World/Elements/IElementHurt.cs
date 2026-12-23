using UnityEngine;

namespace Hotshot.World
{
    /// <summary>Something fire can hurt, beside its Elements (Combat's Health: World can't see it).</summary>
    public interface IElementHurt
    {
        /// <summary>SERVER: this much damage at a point (world). Attacker: whoever started the fire, or null.</summary>
        void ServerElementHurt(float amount, Vector3 point, ulong attackerClientId, Transform attacker);
    }
}
