using UnityEngine;

namespace Hotshot.Core
{
    /// <summary>
    /// The debug overlay's look, in one place: state colours, text styles and the drawing primitives (fills, lines).
    /// Colours say what something is doing, the same everywhere: green fine/feeding, amber careful, red danger,
    /// blue vehicles, cyan routes, grey neutral.
    /// </summary>
    public static class DebugStyle
    {
        public static readonly Color Ok = new(0.44f, 0.82f, 0.55f);
        public static readonly Color Warn = new(0.95f, 0.72f, 0.29f);
        public static readonly Color Bad = new(1f, 0.42f, 0.37f);
        public static readonly Color Vehicle = new(0.42f, 0.66f, 1f);
        public static readonly Color Route = new(0.31f, 0.84f, 0.91f);
        public static readonly Color Neutral = new(0.6f, 0.64f, 0.68f);
        public static readonly Color Text = new(0.9f, 0.91f, 0.92f);
        public static readonly Color Dim = new(0.6f, 0.64f, 0.68f);

        internal static readonly Color PanelBack = new(0.06f, 0.07f, 0.09f, 0.92f);
        internal static readonly Color CardBack = new(0.06f, 0.07f, 0.09f, 0.8f);
        internal static readonly Color TagBack = new(0.06f, 0.07f, 0.09f, 0.88f);
        internal static readonly Color Edge = new(0.23f, 0.26f, 0.3f, 1f);
        internal static readonly Color Track = new(1f, 1f, 1f, 0.1f);
        internal static readonly Color Selected = new(0.23f, 0.27f, 0.32f, 1f);

        public const float KeyWidth = 92f;
        public const float FirstColumn = 86f, Column = 52f;   // small tables: names, then numbers

        public static GUIStyle Title, Section, Key, Value, ValueRight, OnBar, Small, Tag, Button, Chip, Panel, Card;

        private static Font _mono;
        private static Texture2D _panelTexture, _cardTexture;

        /// <summary>Make the styles (inside OnGUI: GUI.skin only exists there). Cheap after the first time.</summary>
        internal static void Ensure()
        {
            if (Title != null && _mono != null) return;   // _mono == null: destroyed (left Play Mode, recompiled)
            _mono = Font.CreateDynamicFontFromOSFont(new[] { "Consolas", "Menlo", "DejaVu Sans Mono", "Courier New" }, 12);
            _mono.hideFlags = HideFlags.HideAndDontSave;  // not destroyed with the play session

            GUIStyle Label(int size, FontStyle style = FontStyle.Normal, bool mono = false) =>
                new(GUI.skin.label)
                {
                    fontSize = size, fontStyle = style, wordWrap = false, richText = false,
                    font = mono ? _mono : null, normal = { textColor = Text }, padding = new RectOffset(0, 0, 1, 1),
                    margin = new RectOffset(0, 0, 1, 1),
                };

            Title = Label(14, FontStyle.Bold);
            Section = Label(10, FontStyle.Bold);
            Section.normal.textColor = Dim;
            Key = Label(12, mono: true);
            Key.normal.textColor = Dim;
            Value = Label(12, mono: true);
            Value.wordWrap = true;
            ValueRight = Label(12, mono: true);
            ValueRight.alignment = TextAnchor.UpperRight;
            OnBar = Label(11, mono: true);
            OnBar.alignment = TextAnchor.MiddleLeft;
            Small = Label(11, mono: true);
            Small.normal.textColor = Dim;
            Small.wordWrap = true;
            Tag = Label(12, FontStyle.Bold, mono: true);
            Tag.alignment = TextAnchor.MiddleLeft;

            Button = new GUIStyle(GUI.skin.button) { fontSize = 12, padding = new RectOffset(8, 8, 4, 4) };
            Chip = new GUIStyle(GUI.skin.button) { fontSize = 12, padding = new RectOffset(10, 10, 4, 4) };

            _panelTexture = Solid(PanelBack);
            _cardTexture = Solid(CardBack);
            Panel = new GUIStyle { normal = { background = _panelTexture }, padding = new RectOffset(12, 12, 10, 12) };
            Card = new GUIStyle { normal = { background = _cardTexture }, padding = new RectOffset(12, 12, 8, 8) };
        }

        private static Texture2D Solid(Color colour)
        {
            var texture = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            texture.SetPixel(0, 0, colour);
            texture.Apply();
            return texture;
        }

        /// <summary>A filled rectangle (GUI space).</summary>
        public static void Fill(Rect r, Color colour)
        {
            Color old = GUI.color;
            GUI.color = colour;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        /// <summary>A rectangle's outline.</summary>
        public static void Outline(Rect r, Color colour, float width = 1f)
        {
            Fill(new Rect(r.x, r.y, r.width, width), colour);
            Fill(new Rect(r.x, r.yMax - width, r.width, width), colour);
            Fill(new Rect(r.x, r.y, width, r.height), colour);
            Fill(new Rect(r.xMax - width, r.y, width, r.height), colour);
        }

        /// <summary>A small square dot in a colour (the state light on tags and titles).</summary>
        public static void Dot(Vector2 centre, Color colour, float size = 8f) =>
            Fill(new Rect(centre.x - size * 0.5f, centre.y - size * 0.5f, size, size), colour);

        /// <summary>A straight line between two GUI points.</summary>
        public static void Line(Vector2 a, Vector2 b, Color colour, float width)
        {
            Vector2 d = b - a;
            float length = d.magnitude;
            if (length < 1f) return;
            Matrix4x4 oldMatrix = GUI.matrix;
            Color oldColour = GUI.color;
            GUI.color = colour;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
            GUI.DrawTexture(new Rect(a.x, a.y - width * 0.5f, length, width), Texture2D.whiteTexture);
            GUI.matrix = oldMatrix;
            GUI.color = oldColour;
        }

        /// <summary>Where a world point is on screen (GUI space: y down), or false if it's behind the camera.</summary>
        public static bool OnScreen(Camera camera, Vector3 world, out Vector2 at)
        {
            Vector3 p = camera.WorldToScreenPoint(world);
            at = new Vector2(p.x, Screen.height - p.y);
            return p.z > 0f;
        }
    }
}
