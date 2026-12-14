using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Netcode;
using Hotshot.Vehicles;
using Hotshot.World;

namespace Hotshot.Claimants
{
    /// <summary>
    /// DEBUG KEYS: spawn claimants (the Claimant prefab, from the network prefab list) after the vehicle. Host only: the
    /// server simulates them, and every player sees them. Starts itself in the editor and debug builds; nothing to set
    /// up beyond a spawned Vehicle.
    ///   F8  behind the truck, on the ground     F9  beside it, at its speed     F10 in its path, still
    ///   with Ctrl: a big one (Big Biomass)      with Alt: a small one (Small Biomass)
    ///   F11 remove them all                     F12 shake every one off (as if shot off)
    ///   Shift+F8  drop food (a body) 6 m in front of the camera      Shift+F11 remove all spawned food
    ///   Food is the first prefab with an Organic in the network prefab list.
    /// The readout (bottom left, host) shows what each wants, how it's holding and how hurt it is.
    /// </summary>
    public sealed class ClaimantDebugSpawner : MonoBehaviour
    {
#if UNITY_EDITOR || DEBUG
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            var go = new GameObject("[Debug] Claimant keys");
            DontDestroyOnLoad(go);
            go.AddComponent<ClaimantDebugSpawner>();
        }
#endif

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return;
            bool behind = kb.f8Key.wasPressedThisFrame, beside = kb.f9Key.wasPressedThisFrame, ahead = kb.f10Key.wasPressedThisFrame;
            bool clear = kb.f11Key.wasPressedThisFrame, shake = kb.f12Key.wasPressedThisFrame;
            if (!behind && !beside && !ahead && !clear && !shake) return;

            NetworkManager net = NetworkManager.Singleton;
            if (net == null || !net.IsServer)
            {
                Debug.LogWarning("[ClaimantDebugSpawner] Host only: start as host (the server simulates claimants).");
                return;
            }
            if (kb.shiftKey.isPressed)
            {
                if (behind) SpawnFood(net);
                else if (clear) ClearFood();
                return;
            }
            if (clear)
            {
                foreach (ClaimantMotor c in FindObjectsByType<ClaimantMotor>())
                    if (c.IsSpawned) c.NetworkObject.Despawn(true);   // spawned ones only: nothing is placed in the scene
                return;
            }
            if (shake)
            {
                foreach (ClaimantMass m in FindObjectsByType<ClaimantMass>())
                    if (m.IsSpawned && m.Body != null) m.ServerShakeOff(-m.Body.linearVelocity * 0.35f + Vector3.up * 5f);
                return;
            }
            float biomass = kb.ctrlKey.isPressed ? BigBiomass : kb.altKey.isPressed ? SmallBiomass : 0f;   // 0: Start Biomass
            Spawn(net, behind ? Where.Behind : beside ? Where.Beside : Where.Ahead, biomass);
        }

        private enum Where { Behind, Beside, Ahead }

        private const float BigBiomass = 80f, SmallBiomass = 6f;

        private static void Spawn(NetworkManager net, Where where, float biomass)
        {
            NetworkObject prefab = FindPrefab(net);
            if (prefab == null)
            {
                Debug.LogError("[ClaimantDebugSpawner] No prefab with a ClaimantMotor in the NetworkManager's prefab list " +
                               "(Prefabs/Claimant should be in DefaultNetworkPrefabs).");
                return;
            }
            Vehicle vehicle = FindAnyObjectByType<Vehicle>();
            Rigidbody truck = vehicle != null && vehicle.IsSpawned ? vehicle.Body : null;
            if (truck == null)
            {
                Debug.LogError("[ClaimantDebugSpawner] No spawned Vehicle with a Rigidbody: nothing for it to go after.");
                return;
            }

            Vector3 forward = truck.transform.forward, velocity = truck.linearVelocity, position;
            switch (where)
            {
                case Where.Behind:
                    position = Ground(truck.position - forward * 15f);
                    velocity = Vector3.zero;
                    break;
                case Where.Beside:
                    position = truck.position + Vector3.Cross(Vector3.up, forward).normalized * 3.5f + Vector3.up * 0.5f;
                    break;
                default:
                    position = Ground(truck.position + forward * Mathf.Max(20f, velocity.magnitude * 1.5f));
                    velocity = Vector3.zero;
                    break;
            }

            NetworkObject spawned = Instantiate(prefab, position, Quaternion.identity);
            spawned.GetComponent<ClaimantMotor>().ServerSetUp(vehicle, biomass);
            spawned.Spawn(true);
            ClaimantMass mass = spawned.GetComponent<ClaimantMass>();
            if (mass.Body != null) mass.Body.linearVelocity = velocity;
        }

        private static void SpawnFood(NetworkManager net)
        {
            NetworkObject prefab = null;
            foreach (NetworkPrefab entry in net.NetworkConfig.Prefabs.Prefabs)
                if (entry.Prefab != null && entry.Prefab.TryGetComponent(out Organic _))
                {
                    prefab = entry.Prefab.GetComponent<NetworkObject>();
                    break;
                }
            if (prefab == null)
            {
                Debug.LogError("[ClaimantDebugSpawner] No prefab with an Organic in the NetworkManager's prefab list " +
                               "(add the food body prefab to DefaultNetworkPrefabs).");
                return;
            }
            Camera cam = Camera.main;
            if (cam == null)
            {
                Debug.LogError("[ClaimantDebugSpawner] No main camera to drop food in front of.");
                return;
            }
            Vector3 ahead = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            Vector3 position = Ground(cam.transform.position + ahead * 6f) + Vector3.up * 1f;
            NetworkObject spawned = Instantiate(prefab, position, Quaternion.LookRotation(ahead));
            spawned.Spawn(true);
        }

        private static void ClearFood()
        {
            foreach (Organic food in FindObjectsByType<Organic>())
                if (food.TryGetComponent(out NetworkObject n) && n.IsSpawned) n.Despawn(true);
        }

        private static Vector3 Ground(Vector3 near)
        {
            Vector3 from = near + Vector3.up * 20f;
            return Physics.Raycast(from, Vector3.down, out RaycastHit hit, 60f, ~0, QueryTriggerInteraction.Ignore)
                ? hit.point + Vector3.up * 0.5f
                : near;
        }

        private static NetworkObject FindPrefab(NetworkManager net)
        {
            foreach (NetworkPrefab entry in net.NetworkConfig.Prefabs.Prefabs)
                if (entry.Prefab != null && entry.Prefab.TryGetComponent(out ClaimantMotor _))
                    return entry.Prefab.GetComponent<NetworkObject>();
            return null;
        }

        private void OnGUI()
        {
            NetworkManager net = NetworkManager.Singleton;
            if (net == null || !net.IsServer) return;
            ClaimantMind[] all = FindObjectsByType<ClaimantMind>();
            float y = Screen.height - 24f * (all.Length + 1) - 10f;
            GUI.Label(new Rect(10, y, 900, 22), "CLAIMANTS  F8 behind  F9 beside  F10 in its path  F11 remove  F12 shake off   " +
                                               "Shift+F8 food  Shift+F11 remove food");
            foreach (ClaimantMind mind in all)
            {
                y += 24f;
                ClaimantMass m = mind.Body;
                string wants = mind.Current != null ? mind.Current.GetType().Name : "nothing";
                if (mind.Current is Feed feed && feed.Target != null)
                    wants += $" ({feed.Target.name} {feed.Target.Biomass:0}, score {feed.Score:0.0}, {Vector3.Distance(m.transform.position, feed.Target.Center):0} m)"
                             + (feed.IsEating ? "  EATING" : mind.Motor.Dragging ? "  DRAGGING" : "");
                GUI.Label(new Rect(10, y, 1600, 22),
                    $"wants {wants}   hunger {mind.Feelings.Hunger:0.00}   biomass {mind.Motor.Biomass:0.0}   {mind.Motor.Situation}   holding {m.Holding} (truck {m.HoldingVehicle})   " +
                    $"size {m.Scale:0.00}   tentacles {mind.Wounds.ArmsLeft}/{mind.Growth.Target}   health {mind.GetComponent<Hotshot.Combat.Health>().Current:0}" +
                    (m.Stuck > 0.4f ? "   STUCK" : ""));
            }
        }
    }
}
