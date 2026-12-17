using Unity.Netcode;
using UnityEngine;
using Hotshot.Characters;
using Hotshot.Core;

namespace Hotshot.Npc
{
    /// <summary>
    /// spawn npc [x y z]: a test NPC, facing you, from the NetworkManager's prefab list (the first prefab with a
    /// CharacterRoot and a brain that isn't a player's: NPC_Dummy). The host spawns it (the server owns NPCs). Remove
    /// them with remove @e[type=npc].
    /// </summary>
    public static class NpcConsole
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Register() => ConsoleCommands.AddSpawn("npc", SpawnNpc);

        private static string SpawnNpc(ConsoleCall call, Vector3 at, Vector3 facing)
        {
            call.End();
            NetworkObject prefab = FindPrefab();
            if (prefab == null)
            {
                const string Missing = "no NPC prefab (a CharacterRoot with a brain that isn't a player's) in the " +
                                       "NetworkManager's prefab list (add Prefabs/NPC_Dummy to DefaultNetworkPrefabs)";
                Debug.LogError($"[NpcConsole] {Missing}.");
                throw new ConsoleError(Missing);
            }

            NetworkObject npc = Object.Instantiate(prefab, at + Vector3.up * 0.2f, Quaternion.LookRotation(facing));
            npc.Spawn(destroyWithScene: true);   // server-owned
            return $"NPC ({prefab.name})";
        }

        private static NetworkObject FindPrefab()
        {
            NetworkConfig config = NetworkManager.Singleton.NetworkConfig;
            foreach (NetworkPrefab entry in config.Prefabs.Prefabs)
            {
                GameObject prefab = entry.Prefab;
                if (prefab == null || prefab == config.PlayerPrefab || !prefab.TryGetComponent(out CharacterRoot _)) continue;
                ICharacterBrain brain = prefab.GetComponent<ICharacterBrain>();
                if (brain != null && !brain.IsPlayerControlled) return prefab.GetComponent<NetworkObject>();
            }
            return null;
        }
    }
}
