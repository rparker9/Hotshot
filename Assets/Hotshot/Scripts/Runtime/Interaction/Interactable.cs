using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Interaction
{
    /// <summary>
    /// Base class for anything a player can use with E: pickups, buttons, doors, vehicle seats...
    /// An IInteractor (CharacterInteraction, on players) picks one: the one whose collider you're pointing at, or else
    /// the one you're looking toward (your eye within Interact Range of its PromptPoint, and the point within Prompt
    /// Radius of the line you're looking along). It shows the Verb and asks the server to use it at a point: the PromptPoint for most
    /// things, where you pointed for a Pickup (PointFor). The server settles the point (ServerResolvePoint) and checks
    /// range and line of sight to it. Every enabled Interactable is listed in All.
    ///
    /// Put on a NetworkObject (or anywhere under one: the interactor searches the parent chain).
    /// Several Interactables on one object are allowed; the highest Priority that's usable wins.
    /// </summary>
    public abstract class Interactable : NetBehaviour
    {
        [Header("Interaction")]
        [Tooltip("Prompt text, e.g. \"Open\", \"Press\". Empty = this type's default.")]
        [SerializeField] private string verb = "";
        [SerializeField] private int priority = 0;
        [Tooltip("Where the prompt points to. Empty = the centre of this object's renderers. " +
                 "Set it on big objects whose centre isn't useful (e.g. a vehicle's door for its seats).")]
        [SerializeField] private Transform promptAnchor;

        [Tooltip("How far (m) the Prompt Anchor can be from the line you're looking along for the prompt to show. " +
                 "The same margin at any distance, so close things are easy to pick.")]
        [Unit("m")][SerializeField, Range(0.05f, 2f)] private float promptRadius = 0.35f;

        [Tooltip("How close your eye must be to the Prompt Anchor to use this: a sphere around it " +
                 "(shown when selected). Checked on the server too.")]
        [Unit("m")][SerializeField, Min(0.1f)] private float interactRange = 2.5f;

        private Renderer[] _renderers;

        private static readonly List<Interactable> s_all = new();

        /// <summary>Every enabled Interactable, for look-based selection.</summary>
        public static IReadOnlyList<Interactable> All => s_all;

        /// <summary>How far (m) PromptPoint can be from the view line and still be selected.</summary>
        public float PromptRadius => promptRadius;

        /// <summary>Radius around PromptPoint your eye must be inside to use this.</summary>
        public float InteractRange => interactRange;

        protected virtual void OnEnable() => s_all.Add(this);
        protected virtual void OnDisable() => s_all.Remove(this);

        // Statics survive Play Mode when domain reload is off; start each session clean.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => s_all.Clear();

        /// <summary>Prompt shown to the player.</summary>
        public string Verb => string.IsNullOrEmpty(verb) ? DefaultVerb : verb;

        /// <summary>Higher wins when several Interactables are on the same object.</summary>
        public int Priority => priority;

        /// <summary>
        /// The point in the world the prompt refers to: Prompt Anchor if set, otherwise the centre of this
        /// object's renderers (or its position if it has none).
        /// </summary>
        public virtual Vector3 PromptPoint
        {
            get
            {
                if (promptAnchor != null) return promptAnchor.position;

                _renderers ??= GetComponentsInChildren<Renderer>();
                bool any = false;
                Bounds bounds = default;
                foreach (Renderer r in _renderers)
                {
                    if (r == null || !r.enabled) continue;
                    if (!any) { bounds = r.bounds; any = true; }
                    else bounds.Encapsulate(r.bounds);
                }
                return any ? bounds.center : transform.position;
            }
        }

        // ============================================================
        // THE POINT IT'S USED AT
        // ============================================================

        /// <summary>
        /// OWNER: the point you'd use it at, given where you aimed (the hit point when pointing at its collider, else
        /// its PromptPoint). The prompt points there and it's sent to the server. Most things: PromptPoint.
        /// </summary>
        public virtual Vector3 PointFor(Vector3 aimedAt) => PromptPoint;

        /// <summary>
        /// SERVER: the point it's really used at, from the one the client sent; false if that's no good. Most things
        /// ignore the client's and use PromptPoint. Range and line of sight are checked to this point.
        /// </summary>
        public virtual bool ServerResolvePoint(Vector3 claimed, out Vector3 point)
        {
            point = PromptPoint;
            return true;
        }

        private void OnDrawGizmosSelected()
        {
            if (!Application.isPlaying) _renderers = null;   // edit mode: renderers may have changed
            Gizmos.color = new Color(0.91f, 0.71f, 0.35f, 0.6f);
            Gizmos.DrawWireSphere(PromptPoint, interactRange);
        }

        /// <summary>
        /// Used by holding Interact, not one press (a revive): the interactor tells the server when you let go or look
        /// away (ServerRelease). Most things: no.
        /// </summary>
        public virtual bool IsHeldUse => false;

        /// <summary>SERVER: the interactor let go of a held use (IsHeldUse). Called even if it never started.</summary>
        public void ServerRelease(IInteractor interactor, ulong clientId)
        {
            if (RequireServer()) OnServerRelease(interactor, clientId);
        }

        protected virtual void OnServerRelease(IInteractor interactor, ulong clientId) { }

        /// <summary>Prompt used when Verb is left empty.</summary>
        protected virtual string DefaultVerb => "Use";

        /// <summary>
        /// CLIENT: should the prompt show? (UI only, not authoritative)
        /// e.g. hide "Pick up" for something already held.
        /// </summary>
        public virtual bool CanInteractLocal(IInteractor interactor) => true;

        /// <summary>SERVER: authoritative check before running the interaction.</summary>
        public virtual bool ServerCanInteract(IInteractor interactor, ulong clientId) => true;

        /// <summary>SERVER: called by the interactor at the resolved point. Validates, then runs OnServerInteract.</summary>
        public void ServerInteract(IInteractor interactor, ulong clientId, Vector3 point)
        {
            if (!RequireServer()) return;
            if (!ServerCanInteract(interactor, clientId)) return;

            OnServerInteract(interactor, clientId, point);
        }

        /// <summary>SERVER: what using this does, at the point ServerResolvePoint settled on.</summary>
        protected abstract void OnServerInteract(IInteractor interactor, ulong clientId, Vector3 point);
    }
}