using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Core
{
    /// <summary>
    /// Where the player who typed a command is looking, captured on THEIR machine when they press Enter, so a command
    /// sent to the host still means their view: ^ and the crosshair are their eyes, @l is what they look at.
    /// </summary>
    public struct ConsoleView : INetworkSerializable
    {
        public const float CrosshairRange = 200f;   // m: the crosshair point is the first surface this close

        public Vector3 Eye;
        public Quaternion Look;
        public bool HasPoint;
        public Vector3 Point;          // under the crosshair
        public bool HasLookedAt;
        public ulong LookedAt;         // @l: its NetworkObjectId

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            NetPosition.Serialize(serializer, ref Eye);
            serializer.SerializeValue(ref Look);
            serializer.SerializeValue(ref HasPoint);
            if (HasPoint) NetPosition.Serialize(serializer, ref Point);
            serializer.SerializeValue(ref HasLookedAt);
            if (HasLookedAt) serializer.SerializeValue(ref LookedAt);
        }

        /// <summary>This machine's view now: the main camera, what's under its crosshair, and what it's looking at.</summary>
        public static ConsoleView Capture()
        {
            var view = new ConsoleView { Look = Quaternion.identity };
            IConsoleTarget me = ConsoleTargets.LocalPlayer();
            Camera cam = Camera.main;
            if (cam == null)
            {
                if (me != null) view.Eye = me.TargetPosition + Vector3.up * 1.6f;
                return view;
            }

            view.Eye = cam.transform.position;
            view.Look = cam.transform.rotation;

            Transform mine = me != null ? me.TargetObject.transform : null;
            RaycastHit[] hits = Physics.RaycastAll(view.Eye, cam.transform.forward, CrosshairRange, ~0, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            foreach (RaycastHit hit in hits)
            {
                if (mine != null && hit.collider.transform.IsChildOf(mine)) continue;   // not your own body or gun
                if (hit.distance >= nearest) continue;
                nearest = hit.distance;
                view.HasPoint = true;
                view.Point = hit.point;
            }

            if (DebugSubjects.LookedAt(cam, s => s is IConsoleTarget t && t != me) is IConsoleTarget looked)
            {
                view.HasLookedAt = true;
                view.LookedAt = looked.TargetObject.NetworkObjectId;
            }
            return view;
        }
    }

    /// <summary>What a command printed: lines to show in the caller's console.</summary>
    public sealed class ConsoleOutput
    {
        public enum Level : byte { Info, Warn, Error, Echo }

        public readonly List<(Level Level, string Text)> Lines = new();

        public void Info(string text) => Lines.Add((Level.Info, text));
        public void Warn(string text) => Lines.Add((Level.Warn, text));
        public void Error(string text) => Lines.Add((Level.Error, text));
    }

    /// <summary>
    /// One run of a command: what was typed, who typed it (and their view), and readers for its arguments. Readers
    /// throw ConsoleError on a mistake, which ends the command with that message: "spawn: biomass 900 is out of range".
    /// </summary>
    public sealed class ConsoleCall
    {
        public readonly ConsoleCommand Command;
        public readonly ConsoleView View;
        /// <summary>The caller's player (@s), or null without one.</summary>
        public readonly IConsoleTarget Me;
        public readonly ConsoleOutput Output;

        private readonly List<string> _words;
        private int _next = 1;   // word 0 is the command

        public ConsoleCall(ConsoleCommand command, List<string> words, ConsoleView view, IConsoleTarget me, ConsoleOutput output)
        {
            Command = command;
            _words = words;
            View = view;
            Me = me;
            Output = output;
        }

        /// <summary>Where ~ is measured from: your feet, or your eyes without a player.</summary>
        public Vector3 Feet => Me != null ? Me.TargetPosition : View.Eye;

        /// <summary>Which way is flat ahead of you (for facing what's spawned).</summary>
        public Vector3 Ahead
        {
            get
            {
                Vector3 flat = Vector3.ProjectOnPlane(View.Look * Vector3.forward, Vector3.up);
                return flat.sqrMagnitude > 1e-4f ? flat.normalized : Vector3.forward;
            }
        }

        public bool More => _next < _words.Count;
        public string Peek => More ? _words[_next] : null;

        public void Say(string text) => Output.Info(text);

        // ============================================================
        // READERS
        // ============================================================

        /// <summary>The next word, or "missing &lt;what&gt; (usage)".</summary>
        public string Next(string what)
        {
            if (!More) throw new ConsoleError($"missing {what} ({Command.Usage})");
            return _words[_next++];
        }

        /// <summary>Nothing left over: "too many arguments: 'x' (usage)".</summary>
        public void End()
        {
            if (More) throw new ConsoleError($"too many arguments: '{_words[_next]}' ({Command.Usage})");
        }

        /// <summary>One of these words (any case), else "no kind 'dragon' (claimant, npc, food)".</summary>
        public string Choice(string what, IEnumerable<string> options)
        {
            string word = Next(what).ToLowerInvariant();
            foreach (string option in options)
                if (option == word) return option;
            throw new ConsoleError(ConsoleCommands.NotOneOf(what, word, options));
        }

        public float Number(string what, float min, float max)
        {
            string word = Next(what);
            if (!float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
                throw new ConsoleError($"{what} '{word}' isn't a number");
            if (value < min || value > max)
                throw new ConsoleError($"{what} {word} is out of range ({Show(min)} to {Show(max)})");
            return value;
        }

        public float OptionalNumber(string what, float min, float max, float otherwise) =>
            More ? Number(what, min, max) : otherwise;

        /// <summary>The next word starts a position (a number, ~ or ^).</summary>
        public bool NextIsPosition => More && IsCoordinate(_words[_next]);

        /// <summary>x y z: numbers are world coordinates, ~ is from your feet along world axes, ^ is left/up/forward of your eyes.</summary>
        public Vector3 Position()
        {
            if (_next + 3 > _words.Count || !IsCoordinate(_words[_next]) || !IsCoordinate(_words[_next + 1])
                || !IsCoordinate(_words[_next + 2]))
                throw new ConsoleError($"a position needs three values, x y z ({Command.Usage})");
            string x = _words[_next], y = _words[_next + 1], z = _words[_next + 2];
            _next += 3;

            int carets = (x[0] == '^' ? 1 : 0) + (y[0] == '^' ? 1 : 0) + (z[0] == '^' ? 1 : 0);
            if (carets == 3)
            {
                // Like Minecraft: ^left ^up ^forward, from your eyes.
                Vector3 offset = new(-Value(x, 1), Value(y, 1), Value(z, 1));
                return View.Eye + View.Look * offset;
            }
            if (carets > 0) throw new ConsoleError("don't mix ^ with numbers or ~ in one position");

            Vector3 feet = Feet;
            return new Vector3(Axis(x, feet.x), Axis(y, feet.y), Axis(z, feet.z));
        }

        /// <summary>A position if one was given, else the point under the crosshair.</summary>
        public Vector3 PositionOrCrosshair()
        {
            if (NextIsPosition) return Position();
            if (View.HasPoint) return View.Point;
            throw new ConsoleError($"nothing under your crosshair within {ConsoleView.CrosshairRange:0} m: give a position (x y z)");
        }

        /// <summary>A selector's picks (at least one): @s @p @l @e @e[type=…].</summary>
        public List<IConsoleTarget> Targets(string what = "targets") => ConsoleTargets.Select(Next(what), this);

        private static bool IsCoordinate(string word) =>
            word.Length > 0 && (word[0] == '~' || word[0] == '^' || float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out _));

        private static float Axis(string word, float from) => word[0] == '~' ? from + Value(word, 1) : Value(word, 0);

        /// <summary>The number in a word from this letter on; nothing there is 0.</summary>
        private static float Value(string word, int start)
        {
            string number = word.Substring(start);
            if (number.Length == 0) return 0f;
            if (float.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)) return value;
            throw new ConsoleError($"'{word}' isn't a coordinate (a number, ~ or ^, optionally followed by one)");
        }

        internal static string Show(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        // ============================================================
        // WORDS
        // ============================================================

        /// <summary>Split a line into words: spaces separate, "double quotes" keep spaces in.</summary>
        public static List<string> Split(string line)
        {
            var words = new List<string>();
            var word = new StringBuilder();
            bool quoted = false, any = false;
            foreach (char c in line)
            {
                if (c == '"')
                {
                    quoted = !quoted;
                    any = true;
                }
                else if (c == ' ' && !quoted)
                {
                    if (any) words.Add(word.ToString());
                    word.Clear();
                    any = false;
                }
                else
                {
                    word.Append(c);
                    any = true;
                }
            }
            if (quoted) throw new ConsoleError("a quote (\") is never closed");
            if (any) words.Add(word.ToString());
            return words;
        }
    }

    /// <summary>Runs a typed line on this machine. DebugConsole decides first whether it should run here or on the host.</summary>
    public static class ConsoleRunner
    {
        public static bool IsHost
        {
            get
            {
                NetworkManager net = NetworkManager.Singleton;
                return net != null && net.IsListening && net.IsServer;
            }
        }

        /// <summary>Run a line as this player (me), with their view. Remote: sent by a client to this host.</summary>
        public static void Run(string line, ConsoleView view, IConsoleTarget me, ConsoleOutput output, bool remote = false)
        {
            List<string> words;
            try { words = ConsoleCall.Split(line); }
            catch (ConsoleError e)
            {
                output.Error(e.Message);
                return;
            }
            if (words.Count == 0) return;

            ConsoleCommand command = ConsoleCommands.Find(words[0]);
            if (command == null)
            {
                string close = ConsoleCommands.Closest(words[0], ConsoleCommands.Names);
                output.Error($"unknown command '{words[0]}'" + (close != null ? $" (did you mean {close}?)" : " (help lists them)"));
                return;
            }
            if (remote && !command.OnHost)
            {
                output.Error($"{command.Name}: runs on your own machine, not the host");
                return;
            }
            if (command.OnHost && !IsHost)
            {
                output.Error($"{command.Name}: not in a game as host (host one, or run it from a client in one)");
                return;
            }

            try { command.Run(new ConsoleCall(command, words, view, me, output)); }
            catch (ConsoleError e) { output.Error($"{command.Name}: {e.Message}"); }
            catch (System.Exception e)
            {
                Debug.LogException(e);
                output.Error($"{command.Name}: failed with {e.GetType().Name} (see the Unity console)");
            }
        }
    }

    /// <summary>Picking targets: the selectors, and the player who's "me" on each machine.</summary>
    public static class ConsoleTargets
    {
        public static readonly string[] Selectors = { "@s", "@p", "@l", "@e" };

        /// <summary>Every live target, this frame. Don't keep the list.</summary>
        public static List<IConsoleTarget> All()
        {
            var all = new List<IConsoleTarget>();
            foreach (IDebugSubject subject in DebugSubjects.Live)
                if (subject is IConsoleTarget target && target.TargetObject != null && target.TargetObject.IsSpawned)
                    all.Add(target);
            return all;
        }

        /// <summary>This machine's own player, or null.</summary>
        public static IConsoleTarget LocalPlayer()
        {
            foreach (IConsoleTarget target in All())
                if (target.TargetType == ConsoleTypes.Player && target.TargetObject.IsOwner) return target;
            return null;
        }

        /// <summary>The player a client owns (on the host: who sent a command), or null.</summary>
        public static IConsoleTarget PlayerOf(ulong clientId)
        {
            foreach (IConsoleTarget target in All())
                if (target.TargetType == ConsoleTypes.Player && target.TargetObject.OwnerClientId == clientId) return target;
            return null;
        }

        public static IConsoleTarget ById(ulong networkObjectId)
        {
            foreach (IConsoleTarget target in All())
                if (target.TargetObject.NetworkObjectId == networkObjectId) return target;
            return null;
        }

        /// <summary>What a selector picks; never empty (picking nothing is a ConsoleError).</summary>
        public static List<IConsoleTarget> Select(string word, ConsoleCall call)
        {
            string s = word.ToLowerInvariant();
            var picked = new List<IConsoleTarget>();
            switch (s)
            {
                case "@s":
                    if (call.Me == null) throw new ConsoleError("@s: you have no player");
                    picked.Add(call.Me);
                    return picked;

                case "@p":
                {
                    IConsoleTarget nearest = null;
                    float best = float.MaxValue;
                    foreach (IConsoleTarget t in All())
                    {
                        if (t.TargetType != ConsoleTypes.Player || t == call.Me) continue;
                        float d = (t.TargetPosition - call.Feet).sqrMagnitude;
                        if (d < best) { best = d; nearest = t; }
                    }
                    if (nearest == null) throw new ConsoleError("@p: there's no other player");
                    picked.Add(nearest);
                    return picked;
                }

                case "@l":
                {
                    IConsoleTarget looked = call.View.HasLookedAt ? ById(call.View.LookedAt) : null;
                    if (looked == null) throw new ConsoleError("@l: you're not looking at anything");
                    picked.Add(looked);
                    return picked;
                }

                case "@e":
                    picked.AddRange(All());
                    if (picked.Count == 0) throw new ConsoleError("@e: there's nothing to pick");
                    return picked;
            }

            if (s.StartsWith("@e[") && s.EndsWith("]"))
            {
                string inside = s.Substring(3, s.Length - 4);
                if (!inside.StartsWith("type="))
                    throw new ConsoleError($"{word}: only type= can go in the brackets (@e[type=claimant])");
                string type = inside.Substring(5);
                if (System.Array.IndexOf(ConsoleTypes.All, type) < 0)
                    throw new ConsoleError("@e: " + ConsoleCommands.NotOneOf("type", type, ConsoleTypes.All));
                foreach (IConsoleTarget t in All())
                    if (t.TargetType == type) picked.Add(t);
                if (picked.Count == 0) throw new ConsoleError($"{word}: there are none");
                return picked;
            }

            if (s.StartsWith("@")) throw new ConsoleError($"'{word}' isn't a selector (@s, @p, @l, @e, @e[type=…])");
            throw new ConsoleError($"'{word}' isn't a target (@s, @p, @l, @e, @e[type=…])");
        }
    }
}
