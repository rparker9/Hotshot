using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// spawn zerog [x y z]: a zero-g field, from the NetworkManager's prefab list (the first prefab with a ZeroGField).
    /// The host spawns it; it ends by itself.
    /// </summary>
    public static class ZeroGConsole
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Register() => ConsoleCommands.AddSpawn("zerog", Spawn);

        private static string Spawn(ConsoleCall call, Vector3 at, Vector3 facing)
        {
            call.End();
            NetworkObject field = Object.Instantiate(FindPrefab(), at, Quaternion.identity);
            field.Spawn(destroyWithScene: true);
            return "zero-g field";
        }

        private static NetworkObject FindPrefab()
        {
            if (NetworkManager.Singleton == null) throw Missing("no NetworkManager in the scene (add the AppRoot prefab)");
            foreach (NetworkPrefab entry in NetworkManager.Singleton.NetworkConfig.Prefabs.Prefabs)
                if (entry.Prefab != null && entry.Prefab.TryGetComponent(out ZeroGField _)) return entry.Prefab.GetComponent<NetworkObject>();
            throw Missing("no prefab with a ZeroGField in the NetworkManager's prefab list (make Prefabs/ZeroGField and add it to " +
                          "DefaultNetworkPrefabs)");
        }

        /// <summary>Missing setup: loud in the Unity console too, not just the debug console.</summary>
        private static ConsoleError Missing(string what)
        {
            Debug.LogError($"[ZeroGConsole] {what}.");
            return new ConsoleError(what);
        }
    }
}
