using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>wet, ignite, freeze: soak, light or freeze what's there. spawn metalbox: something metal to shock.</summary>
    public static class ElementsConsole
    {
        /// <summary>How near the point counts (m), for wet and shock.</summary>
        public const float Reach = 2f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Register()
        {
            ConsoleCommands.AddSpawn("metalbox", SpawnMetalBox);
            ConsoleCommands.Add(new ConsoleCommand
            {
                Name = "ignite", OnHost = true, Summary = "Sets fire to what's there",
                Args = new[] { ConsoleArg.Choice("ground", () => new[] { "ground" }, optional: true), ConsoleArg.Position(optional: true) },
                Details = "The thing nearest the point (your crosshair if left out), within 2 m. With ground: a fire on the ground there.",
                Examples = new[] { "ignite", "ignite ~ ~1 ~", "ignite ground", "ignite ground ^ ^-1.6 ^4" },
                Run = Ignite,
            });
            ConsoleCommands.Add(new ConsoleCommand
            {
                Name = "freeze", OnHost = true, Summary = "Freezes what's there",
                Args = new[] { ConsoleArg.Position(optional: true) },
                Details = "The thing nearest the point (your crosshair if left out), within 2 m. A vehicle: its tyres ice over. " +
                              "The cold blows from you, or into your face if it's you.",
                Examples = new[] { "freeze", "freeze ~ ~1 ~" },
                Run = call =>
                {
                    Vector3 at = call.PositionOrCrosshair();
                    call.End();
                    Elements first = Near(at)[0];
                    string name = first.name.Replace("(Clone)", "");
                    Vector3 wind = Vector3.zero;
                    if (call.Me != null)
                    {
                        Transform me = call.Me.TargetObject.transform;
                        wind = first.transform == me ? -me.forward : first.Center - (me.position + Vector3.up * 1.5f);
                    }
                    if (!first.ServerFreeze(wind))
                        throw new ConsoleError($"{name} won't freeze: " + (first.IsFrozen ? "it's frozen already" : "it thawed a moment ago"));
                    call.Say($"froze {name}");
                },
            });
            ConsoleCommands.Add(new ConsoleCommand
            {
                Name = "superheat", OnHost = true, Summary = "Heats what's there until it explodes",
                Args = new[] { ConsoleArg.Position(optional: true), ConsoleArg.Number("percent", optional: true) },
                Details = "The thing nearest the point (your crosshair if left out), within 2 m. Percent is 1 to 100, 100 if left out: " +
                          "it explodes; at 60 to 99 it's white-hot, and any hit sets it off. A vehicle gets a burst of boost. " +
                          "Percent comes after the position, so setting it means writing one.",
                Examples = new[] { "superheat", "superheat ^ ^ ^5 80" },
                Run = call =>
                {
                    Vector3 at = call.PositionOrCrosshair();
                    float percent = call.OptionalNumber("percent", 1f, 100f, 100f);
                    call.End();
                    Elements first = Near(at)[0];
                    string name = first.name.Replace("(Clone)", "");
                    var lighter = new Elements.Lighter(call.Me != null ? call.Me.TargetObject.OwnerClientId : 0,
                                                       call.Me != null ? call.Me.TargetObject.transform : null);
                    if (!first.ServerSetSuperheat(percent / 100f, lighter))
                        throw new ConsoleError($"{name} won't heat up: " + (first.IsFrozen ? "it's frozen" : "it went off a moment ago"));
                    call.Say($"{name} is {percent:0}% of the way to going critical");
                },
            });
            ConsoleCommands.Add(new ConsoleCommand
            {
                Name = "havoc", OnHost = true, Summary = "Makes gravity go wild for what's there",
                Args = new[] { ConsoleArg.Position(optional: true), ConsoleArg.Number("radius", optional: true), ConsoleArg.Number("seconds", optional: true) },
                Details = "The thing nearest the point (your crosshair if left out), within 2 m; with a radius (1 to 20 m), everything that " +
                          "near, you included. For 0.5 to 20 seconds, 2 if left out. Radius and seconds come after the position, so " +
                          "setting them means writing one.",
                Examples = new[] { "havoc", "havoc ^ ^ ^6 5", "havoc ~ ~1 ~", "havoc ^ ^ ^6 5 4" },
                Run = call =>
                {
                    Vector3 at = call.PositionOrCrosshair();
                    float radius = call.OptionalNumber("radius", 1f, 20f, 0f);
                    float seconds = call.OptionalNumber("seconds", 0.5f, 20f, 2f);
                    call.End();
                    var by = new Elements.Lighter(call.Me != null ? call.Me.TargetObject.OwnerClientId : 0,
                                                  call.Me != null ? call.Me.TargetObject.transform : null);
                    var caught = new List<Elements>();
                    if (radius > 0f) Elements.Near(at, radius, caught);
                    else caught.Add(Near(at)[0]);
                    if (caught.Count == 0) throw new ConsoleError($"nothing within {radius:0.#} m of there");
                    int done = 0;
                    foreach (Elements body in caught)
                        if (body.ServerHavoc(seconds, by)) done++;
                    if (done == 0) throw new ConsoleError($"{caught[0].name.Replace("(Clone)", "")} can't be thrown right now");
                    call.Say(done == 1 ? $"havoc: {caught[0].name.Replace("(Clone)", "")}, for {seconds:0.#} s" : $"havoc: {done} things, for {seconds:0.#} s");
                },
            });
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

        private static void Ignite(ConsoleCall call)
        {
            bool ground = call.Peek == "ground";
            if (ground) call.Next("ground");
            Vector3 at = call.PositionOrCrosshair();
            call.End();
            Elements mine = call.Me != null ? call.Me.TargetObject.GetComponent<Elements>() : null;
            var lighter = new Elements.Lighter(call.Me != null ? call.Me.TargetObject.OwnerClientId : 0,
                                               call.Me != null ? call.Me.TargetObject.transform : null);
            if (ground)
            {
                if (mine == null) throw new ConsoleError("you have no player with an Elements to light it");
                if (WaterZone.Covers(at, 0f)) throw new ConsoleError("that's under water");
                mine.ServerLightGround(at, Vector3.up, lighter);
                call.Say("lit the ground");
                return;
            }
            Elements first = Near(at)[0];
            string name = first.name.Replace("(Clone)", "");
            if (first.ServerIgnite(lighter)) call.Say($"lit {name}");
            else throw new ConsoleError($"{name} won't burn: " + (first.IsMetal ? "it's metal" : first.IsWet ? "it's wet"
                                        : first.IsFrozen ? "it's frozen"
                                        : first.IsBurning ? "it's burning already" : "it burnt a moment ago"));
        }

        /// <summary>HOST: every body within Reach of a point, nearest first. None is a ConsoleError.</summary>
        public static List<Elements> Near(Vector3 at)
        {
            var near = new List<Elements>();
            Elements.Near(at, Reach, near);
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
