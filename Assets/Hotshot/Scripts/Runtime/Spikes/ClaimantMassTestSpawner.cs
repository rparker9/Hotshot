using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Netcode;
using Hotshot.Cargo;
using Hotshot.Claimants;

namespace Hotshot.Spikes
{
    /// <summary>
    /// TEST KEYS for the rebuild: spawns the new tentacle body (the ClaimantMass prefab, from the network prefab list)
    /// on its own, wanting only the cargo. Host only: the server simulates it and every player sees it.
    /// Starts itself in the editor and debug builds; nothing to set up. Switch the old Claimant off while you test.
    ///   F8  on the truck's roof        F9  beside the truck, at its speed        F10 in the truck's path, still
    ///   F11 remove all                  F12 shake every one off (as if shot off)
    /// Tune it live: select "[Test] Claimant mass" in the Hierarchy. Goes away at rebuild step 3.
    /// </summary>
    public sealed class ClaimantMassTestSpawner : MonoBehaviour
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            var go = new GameObject("[Test] Claimant mass keys");
            DontDestroyOnLoad(go);
            go.AddComponent<ClaimantMassTestSpawner>();
        }
#endif

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            bool roof = kb.f8Key.wasPressedThisFrame, beside = kb.f9Key.wasPressedThisFrame, ahead = kb.f10Key.wasPressedThisFrame;
            bool clear = kb.f11Key.wasPressedThisFrame, shake = kb.f12Key.wasPressedThisFrame;
            if (!roof && !beside && !ahead && !clear && !shake) return;

            NetworkManager net = NetworkManager.Singleton;
            if (net == null || !net.IsServer)
            {
                Debug.LogWarning("[ClaimantMassTest] Host only: start as host (the server simulates it).");
                return;
            }
            if (clear)
            {
                foreach (ClaimantMass m in FindObjectsByType<ClaimantMass>(FindObjectsSortMode.None))
                    if (m.IsSpawned) m.NetworkObject.Despawn(true);
                return;
            }
            if (shake)
            {
                foreach (ClaimantMass m in FindObjectsByType<ClaimantMass>(FindObjectsSortMode.None))
                    if (m.IsSpawned) m.ServerShakeOff(-m.Body.linearVelocity * 0.35f + Vector3.up * 5f);
                return;
            }

            NetworkObject prefab = FindPrefab(net);
            if (prefab == null)
            {
                Debug.LogError("[ClaimantMassTest] No prefab with a ClaimantMass in the NetworkManager's prefab list " +
                               "(Prefabs/ClaimantMass should be in DefaultNetworkPrefabs).");
                return;
            }
            CargoLoad cargo = FindAnyObjectByType<CargoLoad>();
            if (cargo == null || cargo.Spot == null || cargo.Vehicle == null)
            {
                Debug.LogError("[ClaimantMassTest] No CargoLoad on a vehicle in the scene: nothing for it to want.");
                return;
            }
            Rigidbody truck = cargo.Vehicle.GetComponent<Rigidbody>();
            if (truck == null)
            {
                Debug.LogError("[ClaimantMassTest] The cargo's vehicle has no Rigidbody.");
                return;
            }

            Bounds box = TruckBounds(truck.transform);
            Vector3 velocity = truck.linearVelocity, position;
            if (roof) position = box.center + Vector3.up * (box.extents.y + 0.8f);
            else if (beside)
                position = box.center + Vector3.Cross(Vector3.up, truck.transform.forward).normalized * (box.extents.magnitude * 0.6f + 1.5f);
            else
            {
                float lead = Mathf.Max(20f, velocity.magnitude * 1.5f);
                position = truck.position + truck.transform.forward * lead + Vector3.up * 3f;
                if (Physics.Raycast(position, Vector3.down, out RaycastHit hit, 20f, ~0, QueryTriggerInteraction.Ignore))
                    position = hit.point + Vector3.up * 0.5f;
                velocity = Vector3.zero;
            }

            NetworkObject spawned = Instantiate(prefab, position, Quaternion.identity);
            spawned.name = "[Test] Claimant mass";
            var mass = spawned.GetComponent<ClaimantMass>();
            mass.ServerSetGoal(cargo.Spot, Vector3.up * 0.3f, truck);
            spawned.Spawn(true);   // builds it
            mass.Body.linearVelocity = velocity;
        }

        private static NetworkObject FindPrefab(NetworkManager net)
        {
            foreach (NetworkPrefab entry in net.NetworkConfig.Prefabs.Prefabs)
                if (entry.Prefab != null && entry.Prefab.TryGetComponent(out ClaimantMass _))
                    return entry.Prefab.GetComponent<NetworkObject>();
            return null;
        }

        private static Bounds TruckBounds(Transform vehicle)
        {
            Bounds b = new(vehicle.position, Vector3.zero);
            foreach (Collider c in vehicle.GetComponentsInChildren<Collider>())
                if (!c.isTrigger && c.enabled) b.Encapsulate(c.bounds);
            return b;
        }

        private void OnGUI()
        {
            NetworkManager net = NetworkManager.Singleton;
            if (net == null || !net.IsServer) return;   // the readout is the server's
            ClaimantMass[] all = FindObjectsByType<ClaimantMass>(FindObjectsSortMode.None);
            if (all.Length == 0) return;
            float y = Screen.height - 24f * (all.Length + 1) - 10f;
            GUI.Label(new Rect(10, y, 800, 22), "CLAIMANT MASS  F8 roof  F9 beside  F10 in its path  F11 remove  F12 shake off");
            foreach (ClaimantMass m in all)
            {
                y += 24f;
                GUI.Label(new Rect(10, y, 800, 22),
                    $"holding {m.Holding} ({m.HoldingVehicle} on the truck)   reaching {m.Moving}   " +
                    $"vs truck {m.RelativeSpeed:0.0} m/s   to cargo {Vector3.Distance(m.Body.position, m.Goal):0.0} m" +
                    (m.Stuck > 0.4f ? "   STUCK" : ""));
            }
        }
    }
}
