using System;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Core
{
    /// <summary>
    /// The console over the network, with named messages (no NetworkObject needed):
    ///  - a client sends a host command (spawn, tp...) to the host with its view (ConsoleView); the host runs it as
    ///    that client's player and sends back what it printed;
    ///  - the host tells every client the game speed (timescale), and late joiners when they connect.
    /// Debug builds only, on both ends: a release host refuses commands. DebugConsole calls Tick every frame.
    /// </summary>
    public static class ConsoleNet
    {
        private const string RunMessage = "Hotshot.Console.Run";
        private const string ReplyMessage = "Hotshot.Console.Reply";
        private const string SpeedMessage = "Hotshot.Console.Speed";

        /// <summary>A reply from the host arrived: print it.</summary>
        public static event Action<ConsoleOutput> Replied;

        private static CustomMessagingManager _registered;
        private static NetworkManager _hooked;

        /// <summary>Every frame: set up the handlers once a game starts; put the speed back to 1 once it ends.</summary>
        public static void Tick()
        {
            NetworkManager net = NetworkManager.Singleton;
            bool listening = net != null && net.IsListening && net.CustomMessagingManager != null;
            if (!listening)
            {
                if (_registered != null)
                {
                    _registered = null;
                    if (!Mathf.Approximately(GamePause.Speed, 1f)) GamePause.SetSpeed(1f);   // the game ended
                }
                return;
            }
            if (_registered == net.CustomMessagingManager) return;

            _registered = net.CustomMessagingManager;
            if (net.IsServer)
            {
                _registered.RegisterNamedMessageHandler(RunMessage, OnRun);
                if (_hooked != net)
                {
                    _hooked = net;
                    net.OnClientConnectedCallback += OnClientConnected;
                }
            }
            else
            {
                _registered.RegisterNamedMessageHandler(ReplyMessage, OnReply);
                _registered.RegisterNamedMessageHandler(SpeedMessage, OnSpeed);
            }
        }

        // ============================================================
        // CLIENT → HOST: a command
        // ============================================================

        /// <summary>CLIENT: send a line to the host to run as our player. False (and why) if there's no host to send to.</summary>
        public static bool SendToHost(string line, ConsoleView view, out string why)
        {
            NetworkManager net = NetworkManager.Singleton;
            if (net == null || !net.IsListening || !net.IsConnectedClient || net.CustomMessagingManager == null)
            {
                why = "not connected to a host";
                return false;
            }
            using var writer = new FastBufferWriter(256, Allocator.Temp, 64 * 1024);
            writer.WriteValueSafe(line);
            writer.WriteValueSafe(view);
            net.CustomMessagingManager.SendNamedMessage(RunMessage, NetworkManager.ServerClientId, writer, NetworkDelivery.ReliableSequenced);
            why = null;
            return true;
        }

        /// <summary>HOST: a client's command. Run it as their player; send back what it printed.</summary>
        private static void OnRun(ulong sender, FastBufferReader reader)
        {
            var output = new ConsoleOutput();
            if (!Debug.isDebugBuild)
            {
                Debug.LogWarning($"[ConsoleNet] Refused a console command from client {sender}: the host isn't a debug build.");
                output.Error("the host isn't a debug build: it doesn't take console commands");
                Reply(sender, output);
                return;
            }

            reader.ReadValueSafe(out string line);
            reader.ReadValueSafe(out ConsoleView view);
            Debug.Log($"[ConsoleNet] Client {sender}: {line}");
            ConsoleRunner.Run(line, view, ConsoleTargets.PlayerOf(sender), output, remote: true);
            Reply(sender, output);
        }

        private static void Reply(ulong client, ConsoleOutput output)
        {
            NetworkManager net = NetworkManager.Singleton;
            if (net == null || !net.IsListening) return;
            using var writer = new FastBufferWriter(256, Allocator.Temp, 256 * 1024);
            writer.WriteValueSafe(output.Lines.Count);
            foreach ((ConsoleOutput.Level level, string text) in output.Lines)
            {
                writer.WriteValueSafe((byte)level);
                writer.WriteValueSafe(text);
            }
            net.CustomMessagingManager.SendNamedMessage(ReplyMessage, client, writer, NetworkDelivery.ReliableFragmentedSequenced);
        }

        /// <summary>CLIENT: the host's reply.</summary>
        private static void OnReply(ulong sender, FastBufferReader reader)
        {
            var output = new ConsoleOutput();
            reader.ReadValueSafe(out int count);
            for (int i = 0; i < count; i++)
            {
                reader.ReadValueSafe(out byte level);
                reader.ReadValueSafe(out string text);
                output.Lines.Add(((ConsoleOutput.Level)level, text));
            }
            Replied?.Invoke(output);
        }

        // ============================================================
        // HOST → CLIENTS: game speed
        // ============================================================

        /// <summary>HOST: set the game speed here and on every client.</summary>
        public static void ServerSetSpeed(float speed)
        {
            GamePause.SetSpeed(speed);
            NetworkManager net = NetworkManager.Singleton;
            if (net == null || !net.IsServer) return;
            foreach (ulong client in net.ConnectedClientsIds)
                if (client != NetworkManager.ServerClientId) SendSpeed(client, speed);
        }

        private static void OnClientConnected(ulong client)
        {
            NetworkManager net = NetworkManager.Singleton;
            if (net == null || !net.IsServer || client == NetworkManager.ServerClientId) return;
            if (!Mathf.Approximately(GamePause.Speed, 1f)) SendSpeed(client, GamePause.Speed);
        }

        private static void SendSpeed(ulong client, float speed)
        {
            using var writer = new FastBufferWriter(8, Allocator.Temp);
            writer.WriteValueSafe(speed);
            NetworkManager.Singleton.CustomMessagingManager.SendNamedMessage(SpeedMessage, client, writer, NetworkDelivery.ReliableSequenced);
        }

        private static void OnSpeed(ulong sender, FastBufferReader reader)
        {
            reader.ReadValueSafe(out float speed);
            GamePause.SetSpeed(speed);
        }

        // Statics survive Play Mode when domain reload is off; start each session clean.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Replied = null;
            _registered = null;
            _hooked = null;
        }
    }
}
