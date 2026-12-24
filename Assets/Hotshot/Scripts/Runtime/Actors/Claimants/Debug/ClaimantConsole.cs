using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.Vehicles;
using Hotshot.World;

namespace Hotshot.Claimants
{
    /// <summary>
    /// What the console can spawn from here (ConsoleCommands.AddSpawn):
    ///  - spawn claimant [x y z] [biomass]: biomass from the prefab's profile range (Min to Max Biomass), its Starting
    ///    Biomass when left out. It hunts the vehicle nearest where it spawns, so there has to be one.
    ///  - spawn food [x y z]: a test body, a prop (an Organic without an IFoodBody, so never a character).
    /// Both prefabs come from the NetworkManager's prefab list (DefaultNetworkPrefabs). The host spawns them; every
    /// player sees them. What a claimant is thinking is in the debug overlay (F3: ClaimantDebugSubject).
    /// </summary>
    public static class ClaimantConsole
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Register()
        {
            ConsoleCommands.AddSpawn("claimant", SpawnClaimant, ClaimantDetails);
            ConsoleCommands.AddSpawn("food", SpawnFood);
        }

        private static string SpawnClaimant(ConsoleCall call, Vector3 at, Vector3 facing)
        {
            NetworkObject prefab = ClaimantPrefab();
            ClaimantProfile.Growth growth = prefab.GetComponent<ClaimantMotor>().Profile.growth;
            float biomass = call.OptionalNumber("biomass", growth.minBiomass, growth.maxBiomass, growth.startingBiomass);
            call.End();

            Vehicle vehicle = NearestVehicle(at);
            if (vehicle == null) throw new ConsoleError("there's no vehicle for it to hunt (claimants need one)");

            NetworkObject spawned = Object.Instantiate(prefab, at + Vector3.up * 1.5f, Quaternion.LookRotation(facing));
            spawned.GetComponent<ClaimantMotor>().ServerSetUp(vehicle, biomass);
            spawned.Spawn(true);
            return $"claimant (biomass {biomass:0}, hunting {vehicle.name.Replace("(Clone)", "")})";
        }

        /// <summary>For `help spawn`: the biomass it takes, from the profile, so it's always what spawn uses.</summary>
        private static string ClaimantDetails()
        {
            ClaimantProfile.Growth growth = ClaimantPrefab().GetComponent<ClaimantMotor>().Profile.growth;
            return $"biomass {growth.minBiomass:0.##} to {growth.maxBiomass:0.##}, default {growth.startingBiomass:0.##}.";
        }

        private static NetworkObject ClaimantPrefab()
        {
            NetworkObject prefab = FindPrefab(p => p.TryGetComponent(out ClaimantMotor _));
            if (prefab == null)
                throw Missing("no prefab with a ClaimantMotor in the NetworkManager's prefab list (add Prefabs/Claimant to DefaultNetworkPrefabs)");
            return prefab;
        }

        private static string SpawnFood(ConsoleCall call, Vector3 at, Vector3 facing)
        {
            call.End();
            NetworkObject prefab = FindPrefab(p => p.TryGetComponent(out Organic _) && !p.TryGetComponent(out IFoodBody _));
            if (prefab == null)
                throw Missing("no test body (an Organic without an IFoodBody) in the NetworkManager's prefab list " +
                              "(add Prefabs/FoodBody to DefaultNetworkPrefabs)");

            NetworkObject spawned = Object.Instantiate(prefab, at + Vector3.up, Quaternion.LookRotation(facing));
            spawned.Spawn(true);
            return $"food ({prefab.name})";
        }

        private static Vehicle NearestVehicle(Vector3 near)
        {
            Vehicle nearest = null;
            float best = float.MaxValue;
            foreach (Vehicle vehicle in Object.FindObjectsByType<Vehicle>())
            {
                if (!vehicle.IsSpawned || vehicle.Body == null) continue;
                float d = (vehicle.transform.position - near).sqrMagnitude;
                if (d < best) { best = d; nearest = vehicle; }
            }
            return nearest;
        }

        private static NetworkObject FindPrefab(System.Func<GameObject, bool> match)
        {
            if (NetworkManager.Singleton == null) throw Missing("no NetworkManager in the scene (add the AppRoot prefab)");
            foreach (NetworkPrefab entry in NetworkManager.Singleton.NetworkConfig.Prefabs.Prefabs)
                if (entry.Prefab != null && match(entry.Prefab)) return entry.Prefab.GetComponent<NetworkObject>();
            return null;
        }

        /// <summary>Missing setup: loud in the Unity console too, not just the debug console.</summary>
        private static ConsoleError Missing(string what)
        {
            Debug.LogError($"[ClaimantConsole] {what}.");
            return new ConsoleError(what);
        }
    }
}
