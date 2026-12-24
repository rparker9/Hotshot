using System;
using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.Core
{
    /// <summary>
    /// The building blocks a subject writes its panel with, one after another: a status line, sections, rows, bars,
    /// small tables (ColumnsHeader, Columns) and action buttons. They draw straight away, in the overlay's style, so every system's panel looks the same.
    ///
    /// Data only the host has (a claimant's mind runs on the server): wrap it in HostOnly("Mind"). On the host it
    /// returns true and you write the rows; on a client it shows a "host only" row instead and returns false.
    /// </summary>
    public sealed class DebugSheet
    {
        private const int ButtonsPerRow = 3;

        /// <summary>This machine is the host: it has the server's data, and host-only actions work.</summary>
        public bool IsHost { get; internal set; }
        /// <summary>Clicks reach it (the cursor is free): buttons are live.</summary>
        internal bool Interactive;

        private int _buttons;

        internal void Begin() => _buttons = 0;

        internal void End()
        {
            if (_buttons > 0) GUILayout.EndHorizontal();
            _buttons = 0;
        }

        /// <summary>One line under its name: what it's doing, in its state's colour.</summary>
        public void Status(string text, Color colour)
        {
            CloseButtons();
            Color old = GUI.color;
            GUI.color = colour;
            GUILayout.Label(text, DebugStyle.Value);
            GUI.color = old;
        }

        public void Section(string title)
        {
            CloseButtons();
            GUILayout.Space(6f);
            GUILayout.Label(title.ToUpperInvariant(), DebugStyle.Section);
        }

        /// <summary>A label on the left, its value on the right.</summary>
        public void Row(string label, string value, Color? colour = null)
        {
            CloseButtons();
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, DebugStyle.Key, GUILayout.Width(DebugStyle.KeyWidth));
            Color old = GUI.color;
            if (colour.HasValue) GUI.color = colour.Value;
            GUILayout.Label(value, DebugStyle.ValueRight);
            GUI.color = old;
            GUILayout.EndHorizontal();
        }

        /// <summary>A label, then a bar from 0 to Max with its text on it, and an optional marker at a value.</summary>
        public void Bar(string label, float value, float max, string text, Color colour, float marker = -1f)
        {
            CloseButtons();
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, DebugStyle.Key, GUILayout.Width(DebugStyle.KeyWidth));
            Rect r = GUILayoutUtility.GetRect(120f, 16f, GUILayout.ExpandWidth(true));
            DebugStyle.Fill(r, DebugStyle.Track);
            float share = max > 0f ? Mathf.Clamp01(value / max) : 0f;
            DebugStyle.Fill(new Rect(r.x, r.y, r.width * share, r.height), colour * new Color(1f, 1f, 1f, 0.85f));
            if (marker >= 0f && max > 0f)
                DebugStyle.Fill(new Rect(r.x + r.width * Mathf.Clamp01(marker / max) - 1f, r.y - 2f, 2f, r.height + 4f),
                                DebugStyle.Text);
            GUI.Label(new Rect(r.x + 4f, r.y, r.width - 8f, r.height), text, DebugStyle.OnBar);
            GUILayout.EndHorizontal();
        }

        /// <summary>A small table's header row: the first column wide (names), the rest narrow (numbers).</summary>
        public void ColumnsHeader(params string[] cells) => Cells(DebugStyle.Key, null, cells);

        /// <summary>A small table's row, in one colour (null: normal). Same column widths as ColumnsHeader.</summary>
        public void Columns(Color? colour, params string[] cells) => Cells(DebugStyle.Value, colour, cells);

        private void Cells(GUIStyle style, Color? colour, string[] cells)
        {
            CloseButtons();
            GUILayout.BeginHorizontal();
            Color old = GUI.color;
            if (colour.HasValue) GUI.color = colour.Value;
            for (int i = 0; i < cells.Length; i++)
                GUILayout.Label(cells[i], style, GUILayout.Width(i == 0 ? DebugStyle.FirstColumn : DebugStyle.Column));
            GUI.color = old;
            GUILayout.EndHorizontal();
        }

        /// <summary>
        /// Data only the host has. Host: true (write the rows). Client: a "host only" row for what, and false.
        /// </summary>
        public bool HostOnly(string what)
        {
            if (IsHost) return true;
            Row(what, "host only", DebugStyle.Dim);
            return false;
        }

        /// <summary>An action on this subject. Host-only ones are greyed out on a client. Three to a row.</summary>
        public void Button(string label, Action run, bool hostOnly = false)
        {
            if (_buttons == 0) GUILayout.Space(8f);
            if (_buttons % ButtonsPerRow == 0)
            {
                if (_buttons > 0) GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
            }
            _buttons++;

            bool usable = Interactive && (!hostOnly || IsHost);
            bool wasEnabled = GUI.enabled;
            GUI.enabled = usable;
            if (GUILayout.Button(hostOnly && !IsHost ? label + " (host)" : label, DebugStyle.Button)) run?.Invoke();
            GUI.enabled = wasEnabled;
        }

        /// <summary>Buttons end their row when anything else is written after them.</summary>
        private void CloseButtons()
        {
            if (_buttons == 0) return;
            GUILayout.EndHorizontal();
            _buttons = 0;
        }
    }

    /// <summary>Lines in the world, drawn over the game (they don't hide behind anything).</summary>
    public sealed class DebugLines
    {
        internal Camera Camera;

        public void Line(Vector3 from, Vector3 to, Color colour, float width = 2f)
        {
            if (Camera == null || !DebugStyle.OnScreen(Camera, from, out Vector2 a) || !DebugStyle.OnScreen(Camera, to, out Vector2 b))
                return;
            DebugStyle.Line(a, b, colour, width);
        }

        /// <summary>From a point along a list of points.</summary>
        public void Path(Vector3 from, IReadOnlyList<Vector3> points, Color colour, float width = 3f)
        {
            Vector3 last = from;
            foreach (Vector3 p in points)
            {
                Line(last, p, colour, width);
                last = p;
            }
        }
    }
}
