using UnityEngine;

namespace Hotshot.Core
{
    /// <summary>
    /// Where players appear in this scene. Put exactly one in every playable scene; NetSession finds it when a
    /// player is approved. Its forward (blue arrow) is the direction players face.
    /// </summary>
    public sealed class PlayerSpawn : MonoBehaviour
    {
        /// <summary>The scene's one spawn. Logs an error and returns null if there are none or several.</summary>
        public static PlayerSpawn Find()
        {
            var all = FindObjectsByType<PlayerSpawn>();
            if (all.Length == 1) return all[0];

            if (all.Length == 0)
                Debug.LogError("[PlayerSpawn] No PlayerSpawn in the scene. Add one: players will appear at (0,0,0).");
            else
                Debug.LogError($"[PlayerSpawn] {all.Length} PlayerSpawns in the scene; there should be one. " +
                               $"Using '{all[0].name}'.", all[0]);
            return all.Length > 0 ? all[0] : null;
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.91f, 0.71f, 0.35f);
            Gizmos.DrawWireSphere(transform.position + Vector3.up, 0.5f);
            Gizmos.DrawLine(transform.position + Vector3.up, transform.position + Vector3.up + transform.forward);
        }
    }
}
