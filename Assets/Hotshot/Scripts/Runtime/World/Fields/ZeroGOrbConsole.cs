using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// spawn orb [x y z]: a zero-g orb, from the NetworkManager's prefab list (the first prefab with a ZeroGOrb), a little above
    /// the point, drifting the way you face. The host spawns it; it ends by itself.
    /// </summary>
    public static class ZeroGOrbConsole
    {
        private const float Lift = 1.2f;   // m

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Register() => ConsoleCommands.AddSpawn("orb", Spawn);

        private static string Spawn(ConsoleCall call, Vector3 at, Vector3 facing)
        {
            call.End();
            NetworkObject orb = Object.Instantiate(FindPrefab(), at + Vector3.up * Lift, Quaternion.identity);
            Vector3 way = call.Me != null ? call.Me.TargetObject.transform.position : at - facing;
            way = Vector3.ProjectOnPlane(at - way, Vector3.up);   // away from whoever asked
            orb.GetComponent<ZeroGOrb>().ServerDrift(way.sqrMagnitude > 0.01f ? way.normalized : Vector3.forward, null);
            orb.Spawn(destroyWithScene: true);
            return "zero-g orb";
        }

        private static NetworkObject FindPrefab()
        {
            if (NetworkManager.Singleton == null) throw Missing("no NetworkManager in the scene (add the AppRoot prefab)");
            foreach (NetworkPrefab entry in NetworkManager.Singleton.NetworkConfig.Prefabs.Prefabs)
                if (entry.Prefab != null && entry.Prefab.TryGetComponent(out ZeroGOrb _)) return entry.Prefab.GetComponent<NetworkObject>();
            throw Missing("no prefab with a ZeroGOrb in the NetworkManager's prefab list (make Prefabs/ZeroGOrb and add it to DefaultNetworkPrefabs)");
        }

        /// <summary>Missing setup: loud in the Unity console too, not just the debug console.</summary>
        private static ConsoleError Missing(string what)
        {
            Debug.LogError($"[ZeroGOrbConsole] {what}.");
            return new ConsoleError(what);
        }
    }
}
