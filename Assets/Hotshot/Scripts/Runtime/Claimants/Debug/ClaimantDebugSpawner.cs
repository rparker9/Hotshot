using UnityEngine;
using Unity.Netcode;
using Hotshot.Vehicles;
using Hotshot.World;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Debug commands for claimants, in the debug menu (` to open; DebugCommands): spawn them after the vehicle (behind
    /// it, beside it at its speed, or in its path) at the Spawn Biomass slider's size, remove them all, shake them all
    /// off. Under Food: drop a test body in front of the camera, or remove them all. Test bodies are props (an Organic
    /// without an IFoodBody, so never a character: NPCs have their own menu). Host only: the server simulates them, and
    /// every player sees them. Starts itself in the editor and debug builds; nothing to set up beyond a spawned Vehicle,
    /// the Claimant prefab and a test body prefab (FoodBody) in the network prefab list.
    /// The readout (bottom left, host, toggled from the menu) shows what each wants, how it's holding and how hurt it is.
    /// </summary>
    public sealed class ClaimantDebugSpawner : MonoBehaviour
    {
        private const string Group = "Claimants";

#if UNITY_EDITOR || DEBUG
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            var go = new GameObject("[Debug] Claimants");
            DontDestroyOnLoad(go);
            go.AddComponent<ClaimantDebugSpawner>();
        }
#endif

        private float _biomass = 20f;
        private bool _readout = true;

        private void Start()
        {
            DebugCommands.AddSlider(this, Group, "Spawn biomass", () => _biomass, v => _biomass = Mathf.Round(v), 3f, 107f);
            DebugCommands.Add(this, Group, "Spawn behind the truck", () => Spawn(Where.Behind, _biomass), hostOnly: true);
            DebugCommands.Add(this, Group, "Spawn beside the truck", () => Spawn(Where.Beside, _biomass), hostOnly: true);
            DebugCommands.Add(this, Group, "Spawn in the truck's path", () => Spawn(Where.Ahead, _biomass), hostOnly: true);
            DebugCommands.Add(this, Group, "Shake them all off", ShakeAll, hostOnly: true);
            DebugCommands.Add(this, Group, "Remove them all", RemoveAll, hostOnly: true);
            DebugCommands.Add(this, "Food", "Drop a test body in front", SpawnFood, hostOnly: true);
            DebugCommands.Add(this, "Food", "Remove all test bodies", ClearFood, hostOnly: true);
            DebugCommands.Add(this, Group, "Readout on/off", () => _readout = !_readout);
        }

        private static void RemoveAll()
        {
            foreach (ClaimantMotor c in FindObjectsByType<ClaimantMotor>())
                if (c.IsSpawned) c.NetworkObject.Despawn(true);   // spawned ones only: nothing is placed in the scene
        }

        private static void ShakeAll()
        {
            foreach (ClaimantMass m in FindObjectsByType<ClaimantMass>())
                if (m.IsSpawned && m.Body != null) m.ServerShakeOff(-m.Body.linearVelocity * 0.35f + Vector3.up * 5f);
        }

        private enum Where { Behind, Beside, Ahead }

        private static void Spawn(Where where, float biomass)
        {
            NetworkManager net = NetworkManager.Singleton;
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

        private static void SpawnFood()
        {
            NetworkManager net = NetworkManager.Singleton;
            NetworkObject prefab = null;
            foreach (NetworkPrefab entry in net.NetworkConfig.Prefabs.Prefabs)
                if (entry.Prefab != null && entry.Prefab.TryGetComponent(out Organic _)
                    && !entry.Prefab.TryGetComponent(out IFoodBody _))   // props only: characters (NPCs) have their own menu
                {
                    prefab = entry.Prefab.GetComponent<NetworkObject>();
                    break;
                }
            if (prefab == null)
            {
                Debug.LogError("[ClaimantDebugSpawner] No test body (an Organic without CharacterFood) in the NetworkManager's " +
                               "prefab list (add Prefabs/FoodBody to DefaultNetworkPrefabs).");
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
                if (food.FoodBody == null && food.TryGetComponent(out NetworkObject n) && n.IsSpawned) n.Despawn(true);   // props only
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
            if (!_readout || net == null || !net.IsServer) return;
            ClaimantMind[] all = FindObjectsByType<ClaimantMind>();
            float y = Screen.height - 24f * (2 * all.Length + 1) - 10f;   // two lines each
            GUI.Label(new Rect(10, y, 900, 22), "CLAIMANTS  (commands in the debug menu: `)");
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

                // Why: who it is, how it feels, and how much it wants each thing it could do.
                y += 24f;
                var why = new System.Text.StringBuilder();
                why.Append($"      int {mind.Traits.Intelligence:0.00}  agg {mind.Traits.Aggression:0.00}  fear {mind.Feelings.Fear:0.00}" +
                           $" (flees at {mind.Traits.FleeAt(mind.Current is Feed { IsEating: true }):0.00})   |");
                for (int i = 0; i < mind.UrgeCount; i++) why.Append($"  {mind.UrgeName(i)} {mind.WantOf(i):0.00}");
                GUI.Label(new Rect(10, y, 1600, 22), why.ToString());
            }
        }
    }
}
