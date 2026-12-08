using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using Hotshot.Characters;
using Hotshot.Vehicles;

namespace Hotshot.Npc
{
    /// <summary>
    /// Debug keys for spawning test NPCs (editor and development builds, on the host). Put one anywhere in the scene
    /// and give it the NPC prefab (which must also be in the NetworkManager's prefab list).
    ///   F5  an NPC Spawn Distance in front of you, facing you;
    ///   F6  an NPC on the nearest vehicle, at Deck Offset in the vehicle's own space (its truck bed);
    ///   F7  despawn every NPC spawned this way.
    /// The host spawns them (the server owns NPCs); on a client the keys only log a warning.
    /// </summary>
    public sealed class NpcDebugSpawner : MonoBehaviour
    {
        [Tooltip("The NPC prefab: a NetworkObject with a CharacterRoot and an NPC brain.")]
        [SerializeField] private NetworkObject npcPrefab;

        [Header("Keys")]
        [SerializeField] private Key spawnKey = Key.F5;
        [SerializeField] private Key deckKey = Key.F6;
        [SerializeField] private Key clearKey = Key.F7;

        [Header("Where")]
        [Tooltip("How far (m) in front of you F5 puts the NPC.")]
        [SerializeField, Min(1f)] private float spawnDistance = 8f;
        [Tooltip("Where F6 puts the NPC, in the nearest vehicle's own space (x right, y up, z forward). " +
                 "Set it over your truck's bed.")]
        [SerializeField] private Vector3 deckOffset = new(0f, 1.6f, -1.6f);

        private readonly List<NetworkObject> _spawned = new();

        private void Awake()
        {
            if (npcPrefab == null)
                Debug.LogError($"[NpcDebugSpawner] {name}: no NPC Prefab assigned. The spawn keys won't work.", this);
            else if (npcPrefab.GetComponent<CharacterRoot>() == null)
                Debug.LogError($"[NpcDebugSpawner] {name}: the NPC Prefab has no CharacterRoot.", this);
        }

        private void Update()
        {
            if (!Debug.isDebugBuild) return;
            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            if (kb[spawnKey].wasPressedThisFrame) SpawnInFront();
            if (kb[deckKey].wasPressedThisFrame) SpawnOnVehicle();
            if (kb[clearKey].wasPressedThisFrame) ClearAll();
        }

        private void SpawnInFront()
        {
            if (!CanSpawn(out CharacterRoot me)) return;
            Vector3 forward = Vector3.ProjectOnPlane(me.AimDirection, Vector3.up);
            if (forward.sqrMagnitude < 1e-4f) forward = me.transform.forward;
            forward.Normalize();

            Vector3 at = me.transform.position + forward * spawnDistance + Vector3.up * 0.2f;
            Spawn(at, Quaternion.LookRotation(-forward, Vector3.up));   // facing you
        }

        private void SpawnOnVehicle()
        {
            if (!CanSpawn(out CharacterRoot me)) return;

            Vehicle nearest = null;
            float best = float.MaxValue;
            foreach (Vehicle vehicle in FindObjectsByType<Vehicle>())
            {
                if (!vehicle.IsSpawned) continue;
                float d = (vehicle.transform.position - me.transform.position).sqrMagnitude;
                if (d < best) { best = d; nearest = vehicle; }
            }
            if (nearest == null)
            {
                Debug.LogWarning("[NpcDebugSpawner] No vehicle to put an NPC on.", this);
                return;
            }
            Transform t = nearest.transform;
            Spawn(t.TransformPoint(deckOffset), Quaternion.Euler(0f, t.eulerAngles.y, 0f));
        }

        private void ClearAll()
        {
            if (!CanSpawn(out _)) return;
            int count = 0;
            foreach (NetworkObject npc in _spawned)
            {
                if (npc == null || !npc.IsSpawned) continue;
                npc.Despawn();   // destroys it on every machine
                count++;
            }
            _spawned.Clear();
            Debug.Log($"[NpcDebugSpawner] Despawned {count} NPC(s).", this);
        }

        /// <summary>Only the host spawns (the server owns NPCs), and only with a prefab and a local player to place it by.</summary>
        private bool CanSpawn(out CharacterRoot me)
        {
            me = LocalPlayer.Root;
            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening)
            {
                Debug.LogWarning("[NpcDebugSpawner] Not in a game.", this);
                return false;
            }
            if (!nm.IsServer)
            {
                Debug.LogWarning("[NpcDebugSpawner] Only the host can spawn NPCs (the server owns them).", this);
                return false;
            }
            if (npcPrefab == null)
            {
                Debug.LogError("[NpcDebugSpawner] No NPC Prefab assigned.", this);
                return false;
            }
            if (me == null)
            {
                Debug.LogWarning("[NpcDebugSpawner] No local player to spawn by.", this);
                return false;
            }
            return true;
        }

        private void Spawn(Vector3 position, Quaternion rotation)
        {
            NetworkObject npc = Instantiate(npcPrefab, position, rotation);
            npc.Spawn(destroyWithScene: true);   // server-owned
            _spawned.Add(npc);
            Debug.Log($"[NpcDebugSpawner] Spawned {npc.name} at {position}.", this);
        }
    }
}
