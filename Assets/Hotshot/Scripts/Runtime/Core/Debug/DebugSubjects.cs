using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Hotshot.Core
{
    /// <summary>
    /// Something the debug overlay (DebugOverlay, F3) can show: a claimant, a character, a vehicle... A system makes one
    /// for each of its things and registers it (DebugSubjects.Add); the overlay does all the drawing, so no system has an
    /// OnGUI of its own. A subject only describes: the tag over it, its sheet in the panel, lines in the world.
    ///
    /// Everything here is called from the overlay's OnGUI, every frame it's shown: keep it to reading values.
    /// Actions (buttons on the sheet) run when clicked, on this machine; host-only ones only on the host.
    /// </summary>
    public interface IDebugSubject
    {
        /// <summary>Its filter group, as the chip reads: "Claimants", "Characters", "Vehicles", "World".</summary>
        string DebugKind { get; }
        /// <summary>Its name, at the top of its panel and pinned card ("Claimant 12").</summary>
        string DebugName { get; }
        /// <summary>Still there to show (spawned, not destroyed).</summary>
        bool DebugAlive { get; }
        /// <summary>Where its tag sits (world), just above it.</summary>
        Vector3 DebugAnchor { get; }
        /// <summary>This is part of it, though it isn't under its owner (a ragdoll's physics bones). What's under its owner
        /// counts anyway.</summary>
        bool DebugIsPart(Transform part) => false;
        /// <summary>This machine's player is it, or sits in it: the crosshair looks past it.</summary>
        bool DebugIsViewer => false;

        /// <summary>One short line, in a colour that says its state: Feed DRAGGING ×1.0.</summary>
        void DebugTag(DebugTag tag);
        /// <summary>Its full readout, in the panel (looked at or pinned).</summary>
        void DebugSheet(DebugSheet sheet);
        /// <summary>Lines in the world (what it's after, its route). Nothing to draw: leave it empty.</summary>
        void DebugLines(DebugLines lines);
    }

    /// <summary>
    /// Every debug subject, in one place. A subject goes away with its owner (a destroyed object), or with Remove.
    /// Starts empty in each Play session. In builds without the debug overlay, registering costs a list entry.
    /// </summary>
    public static class DebugSubjects
    {
        private sealed class Entry
        {
            public IDebugSubject Subject;
            public Object Owner;
        }

        private static readonly List<Entry> _entries = new();
        private static readonly List<IDebugSubject> _live = new();

        /// <summary>Add a subject, gone when its owner is destroyed (or Remove is called).</summary>
        public static void Add(Object owner, IDebugSubject subject)
        {
            if (subject == null) return;
            Remove(subject);
            _entries.Add(new Entry { Subject = subject, Owner = owner });
        }

        public static void Remove(IDebugSubject subject) => _entries.RemoveAll(e => e.Subject == subject);

        /// <summary>How far (m) away a subject can be looked at (the overlay's tags and panel, the console's @l).</summary>
        public const float LookRange = 80f;
        /// <summary>With the crosshair on nothing, how far from the middle of the screen still counts as looking at it: a share
        /// of the screen's height.</summary>
        public const float LookCone = 0.25f;

        private static RaycastHit[] _hits = new RaycastHit[32];

        /// <summary>
        /// What this camera is looking at, among those Include accepts: the subject the crosshair is on; if it's on none,
        /// the one whose anchor is nearest the middle of the screen (inside LookCone). Within LookRange; null if none. The
        /// overlay's panel and the console's @l.
        /// </summary>
        public static IDebugSubject LookedAt(Camera cam, Func<IDebugSubject, bool> include) =>
            UnderCrosshair(cam, include) ?? NearestMiddle(cam, include);

        /// <summary>
        /// The subject whose collider the crosshair is on, or null. It looks past the viewer (your body, the vehicle you sit
        /// in) and what Include refuses, but not through the world.
        /// </summary>
        private static IDebugSubject UnderCrosshair(Camera cam, Func<IDebugSubject, bool> include)
        {
            Transform eye = cam.transform;
            int count;
            while ((count = Physics.RaycastNonAlloc(eye.position, eye.forward, _hits, LookRange, ~0, QueryTriggerInteraction.Ignore)) == _hits.Length)
                _hits = new RaycastHit[_hits.Length * 2];   // full: there may be more

            IDebugSubject nearest = null;
            float best = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                if (_hits[i].distance >= best) continue;
                IDebugSubject subject = Of(_hits[i].collider.transform);
                if (subject != null && (subject.DebugIsViewer || (include != null && !include(subject)))) continue;
                best = _hits[i].distance;
                nearest = subject;   // null: the world is in front
            }
            return nearest;
        }

        /// <summary>The subject this is part of: the closest owner above it (a passenger before their truck), or null.</summary>
        private static IDebugSubject Of(Transform part)
        {
            for (Transform t = part; t != null; t = t.parent)
                foreach (Entry e in _entries)
                    if (e.Owner is Component owner && owner != null && owner.transform == t && e.Subject.DebugAlive) return e.Subject;
            foreach (IDebugSubject subject in Live)
                if (subject.DebugIsPart(part)) return subject;
            return null;
        }

        private static IDebugSubject NearestMiddle(Camera cam, Func<IDebugSubject, bool> include)
        {
            Vector3 eye = cam.transform.position;
            Vector2 middle = new(Screen.width * 0.5f, Screen.height * 0.5f);
            float bestOff = LookCone * Screen.height;
            IDebugSubject best = null;
            foreach (IDebugSubject subject in Live)
            {
                if (include != null && !include(subject)) continue;
                Vector3 anchor = subject.DebugAnchor;
                if ((anchor - eye).sqrMagnitude > LookRange * LookRange) continue;
                if (!DebugStyle.OnScreen(cam, anchor, out Vector2 at)) continue;
                float off = Vector2.Distance(at, middle);
                if (off >= bestOff) continue;
                bestOff = off;
                best = subject;
            }
            return best;
        }

        /// <summary>Every subject still alive, this frame. Don't keep the list.</summary>
        public static IReadOnlyList<IDebugSubject> Live
        {
            get
            {
                _entries.RemoveAll(e => e.Owner == null);
                _live.Clear();
                foreach (Entry e in _entries)
                    if (e.Subject.DebugAlive) _live.Add(e.Subject);
                return _live;
            }
        }

        // Statics survive Play Mode when domain reload is off; start each session clean.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _entries.Clear();
    }

    /// <summary>A subject's tag: one line and the colour of its state.</summary>
    public sealed class DebugTag
    {
        public string Text = "";
        public Color Colour = DebugStyle.Neutral;

        public void Set(string text, Color colour)
        {
            Text = text;
            Colour = colour;
        }
    }
}
