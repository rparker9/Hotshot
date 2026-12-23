using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>wet [x y z] [seconds]: soaks what's there. spawn metalbox: something metal to shock.</summary>
    public static class ElementsConsole
    {
        /// <summary>How near the point counts (m), for wet and shock.</summary>
        public const float Reach = 2f;

        private static Collider[] _overlap = new Collider[64];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Register()
        {
            ConsoleCommands.AddSpawn("metalbox", SpawnMetalBox);
            ConsoleCommands.Add(new ConsoleCommand
            {
                Name = "wet", OnHost = true, Summary = "Soaks what's there",
                Args = new[] { ConsoleArg.Position(optional: true), ConsoleArg.Number("seconds", optional: true) },
                Details = "Everything within 2 m of the point (your crosshair if left out), for 1 to 300 seconds; 10 if left out. " +
                          "Seconds come after the position, so setting them means writing one.",
                Examples = new[] { "wet", "wet ~ ~1 ~", "wet ^ ^ ^5 60" },
                Run = call =>
                {
                    Vector3 at = call.PositionOrCrosshair();
                    float seconds = call.OptionalNumber("seconds", 1f, 300f, 10f);
                    call.End();
                    List<Elements> near = Near(at);
                    foreach (Elements elements in near) elements.ServerWet(seconds);
                    call.Say($"wet: {near.Count} {(near.Count == 1 ? "thing" : "things")}, for {seconds:0.#} s");
                },
            });
        }

        /// <summary>HOST: every body within Reach of a point, nearest first. None is a ConsoleError.</summary>
        public static List<Elements> Near(Vector3 at)
        {
            int count;
            while ((count = Physics.OverlapSphereNonAlloc(at, Reach, _overlap, ~0, QueryTriggerInteraction.Ignore)) == _overlap.Length)
                _overlap = new Collider[_overlap.Length * 2];   // full: there may be more
            var near = new List<Elements>();
            for (int i = 0; i < count; i++)
            {
                Elements elements = Elements.Of(_overlap[i]);
                if (elements != null && !elements.IsInside && !near.Contains(elements)) near.Add(elements);
            }
            if (near.Count == 0) throw new ConsoleError($"nothing within {Reach:0} m of there");
            near.Sort((a, b) => (a.Surface(at) - at).sqrMagnitude.CompareTo((b.Surface(at) - at).sqrMagnitude));
            return near;
        }

        private static string SpawnMetalBox(ConsoleCall call, Vector3 at, Vector3 facing)
        {
            call.End();
            NetworkManager net = NetworkManager.Singleton;
            if (net != null)
                foreach (NetworkPrefab entry in net.NetworkConfig.Prefabs.Prefabs)
                    if (entry.Prefab != null && entry.Prefab.TryGetComponent(out PropBody _) &&
                        entry.Prefab.TryGetComponent(out Elements elements) && elements.IsMetal)
                    {
                        NetworkObject box = Object.Instantiate(entry.Prefab, at + Vector3.up * 0.5f, Quaternion.LookRotation(facing)).GetComponent<NetworkObject>();
                        box.Spawn(destroyWithScene: true);
                        return "metal box";
                    }
            const string missing = "no metal prop in the NetworkManager's prefab list (add Prefabs/Metal Box to DefaultNetworkPrefabs)";
            Debug.LogError($"[ElementsConsole] {missing}.");
            throw new ConsoleError(missing);
        }
    }
}
