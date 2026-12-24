using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// spawn charge [x y z]: a Pressure Cooker's charge, from the NetworkManager's prefab list (the first prefab with a StickyCharge),
    /// stuck to whatever is at the point. The host spawns it; it explodes by itself.
    /// </summary>
    public static class StickyChargeConsole
    {
        private const float Look = 0.3f;   // m above and below the point

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Register() => ConsoleCommands.AddSpawn("charge", Spawn);

        private static string Spawn(ConsoleCall call, Vector3 at, Vector3 facing)
        {
            call.End();
            Collider on = Physics.Raycast(at + Vector3.up * Look, Vector3.down, out RaycastHit hit, Look * 2f, ~0, QueryTriggerInteraction.Ignore)
                ? hit.collider : null;
            StickyCharge charge = Object.Instantiate(FindPrefab(), at, Quaternion.identity);
            charge.ServerStick(on, on != null ? hit.point : at, on != null ? hit.normal : Vector3.up, NetworkManager.ServerClientId, null);
            charge.NetworkObject.Spawn(destroyWithScene: true);
            return $"sticky charge, on {charge.On}";
        }

        private static StickyCharge FindPrefab()
        {
            if (NetworkManager.Singleton == null) throw Missing("no NetworkManager in the scene (add the AppRoot prefab)");
            foreach (NetworkPrefab entry in NetworkManager.Singleton.NetworkConfig.Prefabs.Prefabs)
                if (entry.Prefab != null && entry.Prefab.TryGetComponent(out StickyCharge charge)) return charge;
            throw Missing("no prefab with a StickyCharge in the NetworkManager's prefab list (add Prefabs/StickyCharge to DefaultNetworkPrefabs)");
        }

        /// <summary>Missing setup: loud in the Unity console too, not just the debug console.</summary>
        private static ConsoleError Missing(string what)
        {
            Debug.LogError($"[StickyChargeConsole] {what}.");
            return new ConsoleError(what);
        }
    }
}
