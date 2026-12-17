using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.Combat;

namespace Hotshot.Claimants
{
    /// <summary>
    /// What claimants are thinking, on screen. Three layers, each switched in the debug menu (` > Claimant view):
    ///   Tags:   over every claimant, what it's doing (colour = urge) and its state, so a swarm reads at a glance.
    ///   Lines:  from every claimant to what it's after: food (green), a person (red), else where it's going (grey);
    ///           cyan along the route ahead when it's finding its way round something (SurfaceGrid).
    ///   Focus:  one claimant in full, in a panel on the right: body, mood, every urge's want as a bar, its target.
    ///           By default the one nearest the middle of the screen (look at it); "Focus next" pins one instead,
    ///           "Focus what I look at" goes back to following your view. The focused one is ringed.
    /// Minds only run on the server, so this shows on the host only. Starts itself in the editor and debug builds.
    /// </summary>
    public sealed class ClaimantDebugView : MonoBehaviour
    {
        private const string Group = "Claimant view";
        private const float FocusCone = 0.25f;     // how far from the middle of the screen (share of its height) still counts
        private const float PanelWidth = 300f;

        private static readonly Color StalkColour = new(0.7f, 0.7f, 0.7f);
        private static readonly Color FeedColour = new(0.45f, 0.9f, 0.35f);
        private static readonly Color FightColour = new(1f, 0.35f, 0.3f);
        private static readonly Color FleeColour = new(1f, 0.85f, 0.25f);
        private static readonly Color RouteColour = new(0.3f, 0.9f, 1f);

#if UNITY_EDITOR || DEBUG
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            var go = new GameObject("[Debug] Claimant view");
            DontDestroyOnLoad(go);
            go.AddComponent<ClaimantDebugView>();
        }
#endif

        private bool _tags = true, _lines = true, _focusPanel = true;
        private ClaimantMind _pinned;   // null: focus follows your view
        private readonly List<ClaimantMind> _minds = new();
        private float _nextRefresh;
        private GUIStyle _label, _small, _header, _tag;

        private void Start()
        {
            DebugCommands.Add(this, Group, "Tags on/off", () => _tags = !_tags);
            DebugCommands.Add(this, Group, "Lines on/off", () => _lines = !_lines);
            DebugCommands.Add(this, Group, "Focus panel on/off", () => _focusPanel = !_focusPanel);
            DebugCommands.Add(this, Group, "Focus next", FocusNext);
            DebugCommands.Add(this, Group, "Focus what I look at", () => _pinned = null);
        }

        private static bool IsHost
        {
            get
            {
                NetworkManager net = NetworkManager.Singleton;
                return net != null && net.IsListening && net.IsServer;
            }
        }

        private void Update()
        {
            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.5f;   // claimants come and go; twice a second is plenty
            _minds.Clear();
            foreach (ClaimantMind mind in FindObjectsByType<ClaimantMind>())
                if (mind.Motor != null && mind.Motor.IsSpawned) _minds.Add(mind);
        }

        private void FocusNext()
        {
            if (_minds.Count == 0) return;
            int at = _pinned != null ? _minds.IndexOf(_pinned) : -1;
            _pinned = _minds[(at + 1) % _minds.Count];
        }

        /// <summary>The pinned one, else the live one nearest the middle of the screen (within the focus cone).</summary>
        private ClaimantMind Focused(Camera cam)
        {
            if (_pinned != null && _pinned.Motor.IsSpawned) return _pinned;
            _pinned = null;
            ClaimantMind best = null;
            float bestOff = FocusCone * Screen.height;
            Vector2 middle = new(Screen.width * 0.5f, Screen.height * 0.5f);
            foreach (ClaimantMind mind in _minds)
            {
                if (mind == null || !OnScreen(cam, mind.Body.transform.position, out Vector2 at)) continue;
                float off = Vector2.Distance(at, middle);
                if (off >= bestOff) continue;
                bestOff = off;
                best = mind;
            }
            return best;
        }

        // ============================================================
        // DRAWING
        // ============================================================

        private void OnGUI()
        {
            if (!_tags && !_lines && !_focusPanel) return;
            if (!IsHost) return;   // minds only exist on the server
            Camera cam = Camera.main;
            if (cam == null) return;
            Styles();

            ClaimantMind focused = Focused(cam);
            foreach (ClaimantMind mind in _minds)
            {
                if (mind == null || !mind.Motor.IsSpawned) continue;
                if (_lines && !mind.Wounds.IsDead) DrawTargetLine(cam, mind);
                if (_tags || mind == focused) DrawTag(cam, mind, mind == focused);
            }
            if (_focusPanel) DrawPanel(focused);
        }

        private void DrawTag(Camera cam, ClaimantMind mind, bool focused)
        {
            ClaimantMass body = mind.Body;
            Vector3 over = body.transform.position + Vector3.up * (body.Radius + 0.6f);
            if (!OnScreen(cam, over, out Vector2 at)) return;

            string urge = mind.Current != null ? mind.Current.GetType().Name : "—";
            string text = $"{urge}{State(mind)}  ×{body.Scale:0.0}";
            Vector2 size = _tag.CalcSize(new GUIContent(text));
            var rect = new Rect(at.x - size.x * 0.5f - 4f, at.y - size.y - 2f, size.x + 8f, size.y + 2f);

            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = UrgeColour(mind.Current);
            GUI.Label(rect, text, _tag);
            if (focused) Ring(at + new Vector2(0f, 30f), 18f);
            GUI.color = old;
        }

        private void DrawTargetLine(Camera cam, ClaimantMind mind)
        {
            Vector3 from = mind.Body.transform.position;
            Vector3 to;
            Color colour;
            if (mind.Current is Feed { Target: not null } feed)
            {
                to = feed.Target.Center;
                colour = FeedColour;
            }
            else if (mind.Current is Fight && mind.Motor.Prey != null)
            {
                to = mind.Motor.Prey.transform.position + Vector3.up;
                colour = FightColour;
            }
            else
            {
                to = mind.Body.Goal;
                colour = new Color(1f, 1f, 1f, 0.35f);
            }
            DrawRoute(cam, mind.Body);
            if (!OnScreen(cam, from, out Vector2 a) || !OnScreen(cam, to, out Vector2 b)) return;
            Line(a, b, colour, 2f);
        }

        /// <summary>Following a route round something: the bit ahead it's looked along (cyan), from its knot.</summary>
        private void DrawRoute(Camera cam, ClaimantMass body)
        {
            if (!body.Routing || body.Route.Count == 0) return;
            Vector3 last = body.transform.position;
            foreach (Vector3 p in body.Route)
            {
                if (OnScreen(cam, last, out Vector2 a) && OnScreen(cam, p, out Vector2 b)) Line(a, b, RouteColour, 3f);
                last = p;
            }
        }

        private void DrawPanel(ClaimantMind mind)
        {
            float height = 430f;
            var area = new Rect(Screen.width - PanelWidth - 10f, 10f, PanelWidth, height);
            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.7f);
            GUI.DrawTexture(area, Texture2D.whiteTexture);
            GUI.color = old;

            GUILayout.BeginArea(new Rect(area.x + 8f, area.y + 6f, area.width - 16f, area.height - 12f));
            if (mind == null)
            {
                GUILayout.Label("CLAIMANT VIEW", _header);
                GUILayout.Label("Look at a claimant, or \"Focus next\" in the debug menu (`).", _small);
                GUILayout.EndArea();
                return;
            }

            ClaimantMass body = mind.Body;
            ClaimantMotor motor = mind.Motor;
            ClaimantProfile profile = mind.Profile;
            Health health = mind.GetComponent<Health>();

            GUILayout.Label($"CLAIMANT {mind.Motor.NetworkObjectId}{(_pinned == mind ? "  (pinned)" : "")}", _header);
            GUILayout.Label($"{(mind.Current != null ? mind.Current.GetType().Name : "—")}{State(mind)}   {motor.Situation}   " +
                            $"holding {body.Holding} (truck {body.HoldingVehicle})", _label);

            Section("Body");
            Bar("Biomass", mind.Biomass.Amount, profile.growth.maxBiomass, $"{mind.Biomass.Amount:0.0}  (size ×{body.Scale:0.00})", FeedColour);
            if (health != null) Bar("Health", health.Current, health.Max, $"{health.Current:0} / {health.Max:0}", FightColour);
            Bar("Tentacles", mind.Wounds.TentaclesLeft, ClaimantJobs.Most, $"{mind.Wounds.TentaclesLeft} / {mind.Growth.Target} wanted", StalkColour);

            Section("Mood");
            Bar("Hunger", mind.Feelings.Hunger, 1f, $"{mind.Feelings.Hunger:0.00}", FeedColour);
            float fleeAt = mind.Traits.FleeAt(mind.Current is Feed { IsEating: true });
            Bar("Fear", mind.Feelings.Fear, 1f, $"{mind.Feelings.Fear:0.00}  (flees at {fleeAt:0.00})", FleeColour, fleeAt);
            Bar("Intelligence", mind.Traits.Intelligence, 1f, $"{mind.Traits.Intelligence:0.00}", StalkColour);
            Bar("Aggression", mind.Traits.Aggression, 1f, $"{mind.Traits.Aggression:0.00}", FightColour);

            Section("Wants (strongest wins)");
            for (int i = 0; i < mind.UrgeCount; i++)
            {
                float want = mind.WantOf(i);
                string name = mind.UrgeName(i);
                bool current = mind.Current != null && mind.Current.GetType().Name == name;
                Bar(current ? "> " + name : name, want, 1.5f, $"{want:0.00}", UrgeColourOf(name));
            }

            Section("After");
            GUILayout.Label(Target(mind), _small);
            GUILayout.EndArea();
        }

        // ============================================================
        // WORDS
        // ============================================================

        private static string State(ClaimantMind mind)
        {
            if (mind.Motor.Situation == ClaimantSituation.Dead) return "  DEAD";
            if (mind.Current is Feed { IsEating: true }) return "  EATING";
            if (mind.Biomass.Dragging) return "  DRAGGING";
            if (mind.Body.Stuck > 0.4f) return "  STUCK";
            return "";
        }

        private static string Target(ClaimantMind mind)
        {
            Vector3 here = mind.Body.transform.position;
            if (mind.Current is Feed { Target: not null } feed)
                return $"food: {feed.Target.name}, {feed.Target.Biomass:0} biomass left, {Vector3.Distance(here, feed.Target.Center):0} m\n" +
                       $"score {feed.Score:0.00}, danger {mind.Senses.Danger(feed.Target):0.00} " +
                       $"(judged {mind.Traits.Judge(mind.Senses.Danger(feed.Target)):0.00})";
            if (mind.Motor.Prey != null)
                return $"person: {mind.Motor.Prey.name}, {Vector3.Distance(here, mind.Motor.Prey.transform.position):0} m";
            return $"goal: {mind.Motor.Goal.Kind}, {Vector3.Distance(here, mind.Body.Goal):0} m";
        }

        private static Color UrgeColour(ClaimantUrge urge) => urge == null ? StalkColour : UrgeColourOf(urge.GetType().Name);

        private static Color UrgeColourOf(string name) => name switch
        {
            nameof(Feed) => FeedColour,
            nameof(Fight) => FightColour,
            nameof(Flee) => FleeColour,
            _ => StalkColour,
        };

        // ============================================================
        // PRIMITIVES
        // ============================================================

        private void Styles()
        {
            if (_label != null) return;
            _label = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true };
            _small = new GUIStyle(_label) { fontSize = 11 };
            _header = new GUIStyle(_label) { fontSize = 13, fontStyle = FontStyle.Bold };
            _tag = new GUIStyle(GUI.skin.label) { fontSize = 11, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            _tag.normal.textColor = Color.white;
        }

        private void Section(string title)
        {
            GUILayout.Space(4f);
            GUILayout.Label(title.ToUpperInvariant(), _header);
        }

        /// <summary>A labelled bar from 0 to max, with an optional marker (a line across it at that value).</summary>
        private void Bar(string label, float value, float max, string text, Color colour, float marker = -1f)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, _small, GUILayout.Width(80f));
            Rect r = GUILayoutUtility.GetRect(150f, 14f, GUILayout.ExpandWidth(true));
            Color old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, 0.12f);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = colour;
            float share = max > 0f ? Mathf.Clamp01(value / max) : 0f;
            GUI.DrawTexture(new Rect(r.x, r.y, r.width * share, r.height), Texture2D.whiteTexture);
            if (marker >= 0f && max > 0f)
            {
                GUI.color = Color.white;
                GUI.DrawTexture(new Rect(r.x + r.width * Mathf.Clamp01(marker / max) - 1f, r.y - 2f, 2f, r.height + 4f),
                                Texture2D.whiteTexture);
            }
            GUI.color = Color.white;
            GUI.Label(new Rect(r.x + 4f, r.y - 1f, r.width, r.height + 2f), text, _small);
            GUI.color = old;
            GUILayout.EndHorizontal();
        }

        private static void Line(Vector2 a, Vector2 b, Color colour, float width)
        {
            Vector2 d = b - a;
            float length = d.magnitude;
            if (length < 1f) return;
            Matrix4x4 old = GUI.matrix;
            Color oldColour = GUI.color;
            GUI.color = colour;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
            GUI.DrawTexture(new Rect(a.x, a.y - width * 0.5f, length, width), Texture2D.whiteTexture);
            GUI.matrix = old;
            GUI.color = oldColour;
        }

        private static void Ring(Vector2 at, float radius)
        {
            const int Segments = 16;
            for (int i = 0; i < Segments; i++)
            {
                float a0 = i * Mathf.PI * 2f / Segments, a1 = (i + 1) * Mathf.PI * 2f / Segments;
                Line(at + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * radius,
                     at + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * radius, GUI.color, 2f);
            }
        }

        /// <summary>Where a world point is on screen (GUI space: y down), or false if it's behind the camera.</summary>
        private static bool OnScreen(Camera cam, Vector3 world, out Vector2 at)
        {
            Vector3 p = cam.WorldToScreenPoint(world);
            at = new Vector2(p.x, Screen.height - p.y);
            return p.z > 0f;
        }
    }
}
