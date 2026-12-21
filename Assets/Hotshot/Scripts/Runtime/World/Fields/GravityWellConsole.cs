using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// spawn well [x y z]: a gravity well, from the NetworkManager's prefab list (the first prefab with a GravityWell).
    /// The host spawns it; it ends by itself.
    /// </summary>
    public static class GravityWellConsole
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Register() => ConsoleCommands.AddSpawn("well", Spawn);

        private static string Spawn(ConsoleCall call, Vector3 at, Vector3 facing)
        {
            call.End();
            NetworkObject well = Object.Instantiate(FindPrefab(), at, Quaternion.identity);
            well.Spawn(destroyWithScene: true);
            return "gravity well";
        }

        private static NetworkObject FindPrefab()
        {
            if (NetworkManager.Singleton == null) throw Missing("no NetworkManager in the scene (add the AppRoot prefab)");
            foreach (NetworkPrefab entry in NetworkManager.Singleton.NetworkConfig.Prefabs.Prefabs)
                if (entry.Prefab != null && entry.Prefab.TryGetComponent(out GravityWell _)) return entry.Prefab.GetComponent<NetworkObject>();
            throw Missing("no prefab with a GravityWell in the NetworkManager's prefab list (make Prefabs/GravityWell and add " +
                          "it to DefaultNetworkPrefabs)");
        }

        /// <summary>Missing setup: loud in the Unity console too, not just the debug console.</summary>
        private static ConsoleError Missing(string what)
        {
            Debug.LogError($"[GravityWellConsole] {what}.");
            return new ConsoleError(what);
        }
    }
}
