using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.Interaction;

namespace Hotshot.Characters
{
    /// <summary>
    /// The character's hands. For the local player: finds the Interactable you're looking at and asks the server to use it (E).
    /// Also carries a held Pickup: E drops, Q throws.
    ///
    /// One path for everything: picking up is just the Pickup's interaction.
    /// Input comes from CharacterControl. The HUD reads two kinds of prompt:
    ///   LookTarget  - the thing you're looking at (its Verb and PromptPoint): "Pick up", "Board", "Use".
    ///   ModeActions - what you can do because of what you're doing: "Get out", "Drop", "Throw".
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterRoot))]
    public sealed partial class CharacterInteraction : NetBehaviour, IInteractor
    {
        [Header("Reach")]
        [Tooltip("Extra range the server allows on top of each Interactable's Interact Range: the server sees " +
                 "you slightly behind where you are, so a prompt at the edge of range would otherwise fail.")]
        [Unit("m")][SerializeField, Min(0f)] private float serverRangeSlack = 0.5f;
        [Tooltip("Interactables on these layers can be selected")]
        [SerializeField] private LayerMask interactMask = ~0;
        [Tooltip("What blocks reach on the server (line of sight from the eye to the target)")]
        [SerializeField] private LayerMask reachBlockers = ~0;

        [Header("Carry")]
        [SerializeField] private float carryDistance = 1.8f;
        [SerializeField] private float carryUpdateInterval = 1f / 30f;
        [Tooltip("Pull the held object in when something is between it and the camera")]
        [SerializeField] private bool clampToObstacles = true;
        [Tooltip("What the held object is pulled in front of")]
        [SerializeField] private LayerMask carryObstacleMask = ~0;
        [SerializeField] private float obstaclePadding = 0.15f;
        [Tooltip("Stop the held object colliding with its holder")]
        [SerializeField] private bool ignoreHeldCollision = true;

        [Header("Throw")]
        [SerializeField] private float throwImpulse = 6.5f;

        [Header("References")]
        [Tooltip("Where reach is measured from, here and on the server: the EyePoint (kept on the body's eyes)")]
        [SerializeField] private EyePoint eye;

        // ---- For the HUD (owner) ----

        /// <summary>What E would use right now, or null.</summary>
        public Interactable LookTarget => _lookedAt;

        /// <summary>Actions that come from what you're doing, not what you're looking at. Rebuilt every frame.</summary>
        public IReadOnlyList<ModeAction> ModeActions => _modeActions;

        /// <summary>What you're doing, as far as prompts care. Changes when you sit down, pick up, etc.</summary>
        public ModeContext Context { get; private set; }

        public bool CanThrow => _held != null;

        /// <summary>IInteractor: where we stand.</summary>
        public Vector3 Position => transform.position;

        // ---- Owner ----
        private Interactable _lookedAt;
        private float _nextCarryUpdate;
        private readonly List<ModeAction> _modeActions = new(2);

        // ---- All machines ----
        private CharacterRoot _player;
        private ICharacterView _camera; // a person's: what you're looking at (null for an NPC)
        private Pickup _held;                 // what we're holding (from CharacterRoot.Held)
        private Pickup _ignoringCollisionWith;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake()
        {
            _player = GetComponent<CharacterRoot>();
            _camera = GetComponent<ICharacterView>();
            if (eye == null)
                Debug.LogError($"{name}: CharacterInteraction has no EyePoint assigned.", this);
        }

        public override void OnNetworkSpawn()
        {
            _player.HeldChanged += OnHeldObjectChanged;
            OnHeldObjectChanged(_player.Held);
        }

        public override void OnNetworkDespawn()
        {
            _player.HeldChanged -= OnHeldObjectChanged;
            if (IsServer) ServerDrop();
        }

        private void Update()
        {
            // Looking at things to use them is a person's: the prompt is camera-based. (NPCs don't interact yet.)
            if (!_player.IsLocal || _camera == null || _camera.ViewTransform == null) return;

            _lookedAt = _player.IsSeated ? null : FindLookedAt();
            UpdateModeActions();

            if (_held != null && Time.time >= _nextCarryUpdate)
            {
                _nextCarryUpdate = Time.time + carryUpdateInterval;
                UpdateCarryTargetServerRpc(ComputeCarryTarget());
            }
        }

        // ============================================================
        // INPUT (owner, called by CharacterControl)
        // ============================================================

        /// <summary>E: use what you're looking at, otherwise drop what you're holding.</summary>
        public void RequestPrimaryAction()
        {
            if (!IsOwner) return;
            var target = _lookedAt != null ? new NetworkBehaviourReference(_lookedAt) : default;
            PrimaryActionServerRpc(target);
        }

        /// <summary>Q: throw what you're holding.</summary>
        public void RequestThrow()
        {
            if (IsOwner && _held != null)
                ThrowServerRpc();
        }

        // ============================================================
        // LOOK TARGET & PROMPT (owner)
        // ============================================================

        /// <summary>
        /// The Interactable you're looking toward: your eye within its Interact Range of its PromptPoint, that
        /// point within its Prompt Angle of your view, and nothing in the way. Highest Priority wins, then whichever is closest to the centre of view.
        /// No collider needs to be under the crosshair.
        /// </summary>
        private Interactable FindLookedAt()
        {
            Transform cam = _camera.ViewTransform;
            Vector3 origin = cam.position;
            Vector3 forward = cam.forward;
            Vector3 eyePos = eye.Position;   // range is measured from here, same as the server

            Interactable best = null;
            float bestOff = float.MaxValue;   // angle off the view, as a fraction of the candidate's Prompt Angle

            foreach (Interactable candidate in Interactable.All)
            {
                if ((interactMask & (1 << candidate.gameObject.layer)) == 0) continue;
                if (!IsUsable(candidate) || !candidate.CanInteractLocal(this)) continue;

                Vector3 point = candidate.PromptPoint;
                float range = candidate.InteractRange;
                if ((point - eyePos).sqrMagnitude > range * range) continue;

                Vector3 toPoint = point - origin;
                if (toPoint.sqrMagnitude < 1e-6f) continue;

                float off = Vector3.Angle(forward, toPoint) / candidate.PromptAngle;
                if (off > 1f) continue;   // not looking toward it

                bool better = best == null
                              || candidate.Priority > best.Priority
                              || (candidate.Priority == best.Priority && off < bestOff);

                // Line of sight last: it's the only raycast, and only for a candidate that would win.
                if (better && CanSee(origin, candidate))
                {
                    best = candidate;
                    bestOff = off;
                }
            }
            return best;
        }

        /// <summary>
        /// Nothing between origin and the target's PromptPoint, skipping us and what we hold. The first thing
        /// hit may be the target itself. Used by the prompt (owner) and by the server.
        /// </summary>
        private bool CanSee(Vector3 origin, Interactable target) => CanSee(origin, target, out _);

        private bool CanSee(Vector3 origin, Interactable target, out Collider blocker)
        {
            blocker = null;
            Vector3 toPoint = target.PromptPoint - origin;
            float distance = toPoint.magnitude;
            if (distance < 0.001f) return true;

            var hits = Physics.RaycastAll(origin, toPoint / distance, distance, reachBlockers,
                                          QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            foreach (var hit in hits)
            {
                Transform t = hit.collider.transform;
                if (t.IsChildOf(transform)) continue;
                if (_held != null && t.IsChildOf(_held.transform)) continue;
                if (hit.collider.GetComponentInParent<NetworkObject>() == target.NetworkObject) return true;
                blocker = hit.collider;
                return false;
            }
            return true;
        }

        /// <summary>Hands full: you can still use things, but not pick up a second object.</summary>
        private bool IsUsable(Interactable interactable)
            => interactable != null && !(_held != null && interactable is Pickup);

        /// <summary>What E and Q do because of what you're doing (they match RequestPrimaryAction / RequestThrow).</summary>
        private void UpdateModeActions()
        {
            _modeActions.Clear();

            if (_player.IsSeated)
            {
                bool runaway = _player.SeatVehicle != null && _player.SeatVehicle.IsRunaway;
                Context = runaway ? ModeContext.Runaway : ModeContext.Seated;
                _modeActions.Add(new ModeAction(PromptKey.Interact, runaway ? "Take the wheel" : "Get out"));
            }
            else if (_held != null)
            {
                Context = ModeContext.Holding;
                // E uses what you're looking at if there's something; only otherwise does it drop.
                if (_lookedAt == null) _modeActions.Add(new ModeAction(PromptKey.Interact, "Drop"));
                _modeActions.Add(new ModeAction(PromptKey.Throw, "Throw"));
            }
            else
            {
                Context = ModeContext.None;
            }
        }

        // ============================================================
        // CARRY TARGET (owner)
        // ============================================================

        private Vector3 ComputeCarryTarget()
        {
            Transform cam = _camera.ViewTransform;
            float dist = carryDistance;

            if (clampToObstacles)
            {
                var hits = Physics.RaycastAll(cam.position, cam.forward, carryDistance, carryObstacleMask, QueryTriggerInteraction.Ignore);
                foreach (var h in hits)
                {
                    if (_held != null && h.collider.transform.IsChildOf(_held.transform)) continue; // the held object
                    if (h.collider.transform.IsChildOf(transform)) continue;                       // ourselves
                    dist = Mathf.Min(dist, Mathf.Max(0.25f, h.distance - obstaclePadding));
                }
            }

            return cam.position + cam.forward * dist;
        }

        // ============================================================
        // HELD OBJECT (all machines)
        // ============================================================

        private void OnHeldObjectChanged(NetworkObject heldObj)
        {
            _held = heldObj != null ? heldObj.GetComponent<Pickup>() : null;

            if (!ignoreHeldCollision) return;

            if (_ignoringCollisionWith != null)
                SetCollisionWithHeld(_ignoringCollisionWith, ignore: false);

            _ignoringCollisionWith = _held;

            if (_held != null)
                SetCollisionWithHeld(_held, ignore: true);
        }

        private void SetCollisionWithHeld(Pickup held, bool ignore)
        {
            var mine = GetComponentsInChildren<Collider>(true);
            var theirs = held.GetComponentsInChildren<Collider>(true);

            foreach (var a in mine)
            {
                if (a == null || a.isTrigger) continue;
                foreach (var b in theirs)
                    if (b != null && !b.isTrigger)
                        Physics.IgnoreCollision(a, b, ignore);
            }
        }
    }
}
