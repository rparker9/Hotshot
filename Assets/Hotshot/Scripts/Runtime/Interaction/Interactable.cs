using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Interaction
{
    /// <summary>
    /// Base class for anything a player can use with E: pickups, buttons, doors, vehicle seats...
    /// An IInteractor (CharacterInteraction, on players) picks one PART of one Interactable: the part whose collider
    /// you're pointing at, or else the part you're looking toward (your eye within Interact Range of the part's point,
    /// and the point within Prompt Angle of your view). It shows the Verb and asks the server to use that part.
    /// Most things have one part (Prompt Anchor); a Pickup has one per Rigidbody, so a ragdoll is grabbed by a limb.
    /// Every enabled Interactable is listed in All.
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

        [Tooltip("How far off your view (degrees) the Prompt Anchor can be for the prompt to show. " +
                 "Same feel at any distance; bigger = easier to select.")]
        [SerializeField, Range(1f, 45f)] private float promptAngle = 10f;

        [Tooltip("How close your eye must be to the Prompt Anchor to use this: a sphere around it " +
                 "(shown when selected). Checked on the server too.")]
        [Unit("m")][SerializeField, Min(0.1f)] private float interactRange = 2.5f;

        private Renderer[] _renderers;

        private static readonly List<Interactable> s_all = new();

        /// <summary>Every enabled Interactable, for look-based selection.</summary>
        public static IReadOnlyList<Interactable> All => s_all;

        /// <summary>How far off your view (degrees) PromptPoint can be and still be selected.</summary>
        public float PromptAngle => promptAngle;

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
        public Vector3 PromptPoint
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
        // PARTS (what you can point at)
        // ============================================================

        /// <summary>How many parts can be chosen. One by default (PromptPoint).</summary>
        public virtual int PartCount => 1;

        /// <summary>Where a part is: the prompt points there, and range and line of sight are measured to it.</summary>
        public virtual Vector3 PartPoint(int part) => PromptPoint;

        /// <summary>The part a collider under this belongs to (pointing at it directly), or -1 if none.</summary>
        public virtual int PartOf(Collider collider) => 0;

        private void OnDrawGizmosSelected()
        {
            if (!Application.isPlaying) _renderers = null;   // edit mode: renderers may have changed
            Gizmos.color = new Color(0.91f, 0.71f, 0.35f, 0.6f);
            Gizmos.DrawWireSphere(PromptPoint, interactRange);
        }

        /// <summary>Prompt used when Verb is left empty.</summary>
        protected virtual string DefaultVerb => "Use";

        /// <summary>
        /// CLIENT: should the prompt show? (UI only, not authoritative)
        /// e.g. hide "Pick up" for something already held.
        /// </summary>
        public virtual bool CanInteractLocal(IInteractor interactor) => true;

        /// <summary>SERVER: authoritative check before running the interaction.</summary>
        public virtual bool ServerCanInteract(IInteractor interactor, ulong clientId) => true;

        /// <summary>SERVER: called by the interactor with the part it chose. Validates, then runs OnServerInteract.</summary>
        public void ServerInteract(IInteractor interactor, ulong clientId, int part)
        {
            if (!RequireServer()) return;
            if (part < 0 || part >= PartCount)
            {
                Debug.LogWarning($"[Interactable] {name}: part {part} asked for, it has {PartCount}. Ignored.", this);
                return;
            }
            if (!ServerCanInteract(interactor, clientId)) return;

            OnServerInteract(interactor, clientId, part);
        }

        /// <summary>SERVER: what using this does. Part is which part was chosen (0 for one-part things).</summary>
        protected abstract void OnServerInteract(IInteractor interactor, ulong clientId, int part);
    }
}
