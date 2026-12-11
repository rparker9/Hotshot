using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Marks where claimants take the cargo, or flee to: put it on an empty object somewhere on the map. Whoever spawns a
    /// claimant gives it the nearest one (ClaimantDebugSpawner, for now).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ClaimantDen : MonoBehaviour
    {
        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.6f, 0.3f, 0.9f);
            Gizmos.DrawWireSphere(transform.position, 1.5f);
        }
    }
}
