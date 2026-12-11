using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Netcode;
using Hotshot.Cargo;

namespace Hotshot.Claimants
{
    /// <summary>
    /// DEBUG KEYS: spawn claimants (the Claimant prefab, from the network prefab list) after the cargo, with the nearest
    /// ClaimantDen as their home. Host only: the server simulates them, and every player sees them. Starts itself in the
    /// editor and debug builds; nothing to set up beyond a CargoLoad on a vehicle and a ClaimantDen in the scene.
    ///   F8  behind the truck, on the ground     F9  beside it, at its speed     F10 in its path, still
    ///   F11 remove them all                     F12 shake every one off (as if shot off)
    /// The readout (bottom left, host) shows what each wants, how it's holding and how hurt it is.
    /// </summary>
    public sealed class ClaimantDebugSpawner : MonoBehaviour
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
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
            if (clear)
            {
                foreach (ClaimantMotor c in FindObjectsByType<ClaimantMotor>(FindObjectsSortMode.None))
                    if (c.IsSpawned) c.NetworkObject.Despawn(true);   // spawned ones only: nothing is placed in the scene
                return;
            }
            if (shake)
            {
                foreach (ClaimantMass m in FindObjectsByType<ClaimantMass>(FindObjectsSortMode.None))
                    if (m.IsSpawned && m.Body != null) m.ServerShakeOff(-m.Body.linearVelocity * 0.35f + Vector3.up * 5f);
                return;
            }
            Spawn(net, behind ? Where.Behind : beside ? Where.Beside : Where.Ahead);
        }

        private enum Where { Behind, Beside, Ahead }

        private static void Spawn(NetworkManager net, Where where)
        {
            NetworkObject prefab = FindPrefab(net);
            if (prefab == null)
            {
                Debug.LogError("[ClaimantDebugSpawner] No prefab with a ClaimantMotor in the NetworkManager's prefab list " +
                               "(Prefabs/Claimant should be in DefaultNetworkPrefabs).");
                return;
            }
            CargoLoad cargo = FindAnyObjectByType<CargoLoad>();
            Rigidbody truck = cargo != null && cargo.Vehicle != null ? cargo.Vehicle.GetComponent<Rigidbody>() : null;
            if (truck == null)
            {
                Debug.LogError("[ClaimantDebugSpawner] No CargoLoad on a vehicle with a Rigidbody: nothing for it to go after.");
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
            spawned.GetComponent<ClaimantMotor>().ServerSetUp(cargo, NearestDen(position));
            spawned.Spawn(true);
            ClaimantMass mass = spawned.GetComponent<ClaimantMass>();
            if (mass.Body != null) mass.Body.linearVelocity = velocity;
        }

        private static Vector3 Ground(Vector3 near)
        {
            Vector3 from = near + Vector3.up * 20f;
            return Physics.Raycast(from, Vector3.down, out RaycastHit hit, 60f, ~0, QueryTriggerInteraction.Ignore)
                ? hit.point + Vector3.up * 0.5f
                : near;
        }

        private static Transform NearestDen(Vector3 from)
        {
            Transform best = null;
            float bestDistance = float.MaxValue;
            foreach (ClaimantDen den in FindObjectsByType<ClaimantDen>(FindObjectsSortMode.None))
            {
                float d = (den.transform.position - from).sqrMagnitude;
                if (d >= bestDistance) continue;
                bestDistance = d;
                best = den.transform;
            }
            if (best == null) Debug.LogError("[ClaimantDebugSpawner] No ClaimantDen in the scene: it'll have nowhere to go home to.");
            return best;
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
            ClaimantMind[] all = FindObjectsByType<ClaimantMind>(FindObjectsSortMode.None);
            float y = Screen.height - 24f * (all.Length + 1) - 10f;
            GUI.Label(new Rect(10, y, 900, 22), "CLAIMANTS  F8 behind  F9 beside  F10 in its path  F11 remove  F12 shake off");
            foreach (ClaimantMind mind in all)
            {
                y += 24f;
                ClaimantMass m = mind.Body;
                string wants = mind.Current != null ? mind.Current.GetType().Name : "nothing";
                GUI.Label(new Rect(10, y, 900, 22),
                    $"wants {wants}   {mind.Motor.Situation}   holding {m.Holding} (truck {m.HoldingVehicle})   " +
                    $"tentacles {mind.Wounds.ArmsLeft}   health {mind.GetComponent<Hotshot.Combat.Health>().Current:0}" +
                    (m.Stuck > 0.4f ? "   STUCK" : ""));
            }
        }
    }
}
