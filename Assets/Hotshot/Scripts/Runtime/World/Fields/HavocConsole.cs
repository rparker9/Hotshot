using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// spawn havoc [x y z]: a berserk core, loose (thrashing about on the spot, as when it goes off in your hands), from the NetworkManager's prefab list (the first prefab with a HavocCore), a little
    /// above the point. The host spawns it; it ends by itself.
    /// </summary>
    public static class HavocConsole
    {
        private const float Lift = 1.5f;   // m

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Register() => ConsoleCommands.AddSpawn("havoc", Spawn);

        private static string Spawn(ConsoleCall call, Vector3 at, Vector3 facing)
        {
            call.End();
            NetworkObject core = Object.Instantiate(FindPrefab(), at + Vector3.up * Lift, Quaternion.identity);
            if (call.Me != null)
                core.GetComponent<HavocCore>().ServerThrash(new Elements.Lighter(call.Me.TargetObject.OwnerClientId, call.Me.TargetObject.transform));
            core.Spawn(destroyWithScene: true);
            return "havoc core";
        }

        private static NetworkObject FindPrefab()
        {
            if (NetworkManager.Singleton == null) throw Missing("no NetworkManager in the scene (add the AppRoot prefab)");
            foreach (NetworkPrefab entry in NetworkManager.Singleton.NetworkConfig.Prefabs.Prefabs)
                if (entry.Prefab != null && entry.Prefab.TryGetComponent(out HavocCore _)) return entry.Prefab.GetComponent<NetworkObject>();
            throw Missing("no prefab with a HavocCore in the NetworkManager's prefab list (make Prefabs/HavocCore and add it to " +
                          "DefaultNetworkPrefabs)");
        }

        /// <summary>Missing setup: loud in the Unity console too, not just the debug console.</summary>
        private static ConsoleError Missing(string what)
        {
            Debug.LogError($"[HavocConsole] {what}.");
            return new ConsoleError(what);
        }
    }
}
