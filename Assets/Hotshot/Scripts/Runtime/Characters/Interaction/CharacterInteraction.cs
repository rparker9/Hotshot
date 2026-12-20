using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.Interaction;
using Hotshot.World;

namespace Hotshot.Characters
{
    /// <summary>
    /// The character's hands. For the local player: finds the Interactable you're pointing or looking at and asks the
    /// server to use it (E), at a point: where you pointed, for something to grab.
    /// Also holds a grabbed Pickup with this character's Strength: E drops, Q throws, and its load slows you down.
    ///
    /// One path for everything: picking up is just the Pickup's interaction.
    /// Input comes from CharacterControl. The HUD reads two kinds of prompt:
    ///   LookTarget  - the thing you're looking at (its Verb; LookPoint is where): "Pick up", "Board", "Use".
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

        [Tooltip("What blocks reach on the server (line of sight from the eye to the target)")]
        [SerializeField] private LayerMask reachBlockers = ~0;

        [Tooltip("Pointing straight at something: what the look ray can hit, i.e. what's physical. The first thing it " +
                 "hits is what you point at; if it belongs to an Interactable in reach, it wins over looking toward " +
                 "things. Leave out query-only layers (Hitbox, UI): they'd hide what's behind them.")]
        [SerializeField] private LayerMask pointMask = ~0;
        [Tooltip("How far the look ray goes. Each Interactable's Interact Range still applies.")]
        [Unit("m")][SerializeField, Min(0.5f)] private float pointDistance = 5f;

        [Header("Hands")]
        [Tooltip("Most force the hands can pull with (N), holding the weight up included. ~10 N per kg you can lift.")]
        [Unit("N")][SerializeField, Min(1f)] private float strength = 600f;
        [Tooltip("How firmly a held thing follows your hands (Hz). Higher = snappier. It never bounces.")]
        [Unit("Hz")][SerializeField, Range(0.5f, 10f)] private float firmness = 4f;
        [Tooltip("The grip breaks when what you hold is this far from your hands.")]
        [Unit("m")][SerializeField, Min(0.2f)] private float breakDistance = 1f;
        [Tooltip("The grip breaks when you're pulling with all your strength and it won't budge for this long.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float strainTime = 1f;
        [Tooltip("How much a load slows you, at your full strength. 0.7 = 70% slower. No sprinting under load.")]
        [SerializeField, Range(0f, 1f)] private float loadSlowdown = 0.7f;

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
        [Tooltip("Fastest a throw leaves your hands (m/s): what light things get.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float throwSpeed = 12f;
        [Tooltip("How long a throw pushes with your full Strength (s). Heavy things fly Strength × this ÷ their mass.")]
        [Unit("s")][SerializeField, Min(0f)] private float throwPush = 0.15f;

        [Header("References")]
        [Tooltip("Where reach is measured from, here and on the server: the EyePoint (kept on the body's eyes)")]
        [SerializeField] private EyePoint eye;

        // ---- For the HUD (owner) ----

        /// <summary>What E would use right now, or null.</summary>
        public Interactable LookTarget => _lookedAt;

        /// <summary>Where you'd use it: the prompt's leader line points here.</summary>
        public Vector3 LookPoint => _lookedAtPoint;

        /// <summary>Actions that come from what you're doing, not what you're looking at. Rebuilt every frame.</summary>
        public IReadOnlyList<ModeAction> ModeActions => _modeActions;

        /// <summary>What you're doing, as far as prompts care. Changes when you sit down, pick up, etc.</summary>
        public ModeContext Context { get; private set; }

        public bool CanThrow => _held != null;

        /// <summary>Owner: holding Interact on something that takes a while (a revive). The HUD hides the prompt meanwhile.</summary>
        public bool IsHoldingUse => _holding != null;

        /// <summary>IInteractor: where we stand.</summary>
        public Vector3 Position => transform.position;

        // ---- Owner ----
        private Interactable _lookedAt;
        private Vector3 _lookedAtPoint;
        private float _nextCarryUpdate;
        private readonly List<ModeAction> _modeActions = new(2);
        private Interactable _holding;   // a held use under way (a revive): let go when Interact is released

        // ---- All machines ----
        private CharacterRoot _player;
        private CharacterMovement _movement;
        private ICharacterView _camera; // a person's: what you're looking at (null for an NPC)
        private Pickup _held;                 // what we're holding (from CharacterRoot.Held)
        private Pickup _ignoringCollisionWith;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake()
        {
            _player = GetComponent<CharacterRoot>();
            _movement = GetComponent<CharacterMovement>();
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

            if (_player.IsSeated) _lookedAt = null;
            else _lookedAt = FindLookedAt(out _lookedAtPoint);
            UpdateModeActions();

            // A load slows you down: how much of your strength it takes.
            if (_movement != null) _movement.SpeedScale = _held != null ? 1f - _held.Load * loadSlowdown : 1f;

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
            if (_lookedAt != null && _lookedAt.IsHeldUse) _holding = _lookedAt;
            PrimaryActionServerRpc(target, _lookedAt != null ? _lookedAtPoint : Vector3.zero);
        }

        /// <summary>
        /// Every frame: is Interact still held (on foot, standing)? A held use stops when it's let go or you look
        /// away from it, and the server is told.
        /// </summary>
        public void SetUseHeld(bool held)
        {
            if (!IsOwner || _holding == null) return;
            if (held && _lookedAt == _holding) return;
            if (_holding != null && _holding.IsSpawned) ReleaseServerRpc(new NetworkBehaviourReference(_holding));
            _holding = null;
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
        /// The Interactable you're after, and the point you'd use it at, in two passes:
        ///  1. Pointing: the first thing the look ray hits. If it belongs to a usable Interactable in reach, that's it,
        ///     at the point it gives for where you hit (a ragdoll's hand, if that's under the crosshair).
        ///  2. Looking toward: otherwise your eye within Interact Range of its PromptPoint, that point within Prompt
        ///     Radius of the line you're looking along, nothing in the way. Highest Priority wins, then nearest the line.
        /// </summary>
        private Interactable FindLookedAt(out Vector3 point)
        {
            Transform cam = _camera.ViewTransform;
            Vector3 origin = cam.position;
            Vector3 forward = cam.forward;
            Vector3 eyePos = eye.Position;   // range is measured from here, same as the server

            Interactable pointed = FindPointedAt(origin, forward, eyePos, out point);
            if (pointed != null) return pointed;

            Interactable best = null;
            Vector3 bestPoint = Vector3.zero;
            float bestOff = float.MaxValue;   // distance off the view line, as a fraction of the candidate's Prompt Radius

            foreach (Interactable candidate in Interactable.All)
            {
                if (!IsUsable(candidate) || !candidate.CanInteractLocal(this)) continue;

                Vector3 at = candidate.PointFor(candidate.PromptPoint);
                float range = candidate.InteractRange;
                if ((at - eyePos).sqrMagnitude > range * range) continue;

                Vector3 toPoint = at - origin;
                float along = Vector3.Dot(toPoint, forward);
                if (along <= 0f) continue;                              // behind you
                float aside = (toPoint - forward * along).magnitude;   // how far off the line you're looking along
                float off = aside / candidate.PromptRadius;
                if (off > 1f) continue;   // not looking at it

                bool better = best == null
                              || candidate.Priority > best.Priority
                              || (candidate.Priority == best.Priority && off < bestOff);

                // Line of sight last: it's the only raycast, and only for a candidate that would win.
                if (better && CanSee(origin, candidate, at))
                {
                    best = candidate;
                    bestPoint = at;
                    bestOff = off;
                }
            }
            point = bestPoint;
            return best;
        }

        /// <summary>
        /// Pass 1: the first thing the look ray hits (skipping us and what we hold), if it belongs to a usable
        /// Interactable in reach. Several Interactables on it: the highest Priority.
        /// </summary>
        private Interactable FindPointedAt(Vector3 origin, Vector3 forward, Vector3 eyePos, out Vector3 point)
        {
            point = Vector3.zero;
            var hits = Physics.RaycastAll(origin, forward, pointDistance, pointMask, QueryTriggerInteraction.Ignore);
            if (hits.Length == 0) return null;
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            foreach (var hit in hits)
            {
                Transform t = OwnerOf(hit.collider);
                if (t.IsChildOf(transform)) continue;
                if (_held != null && t.IsChildOf(_held.transform)) continue;

                // The first other thing hit is what we're pointing at; it's either usable or it's in the way.
                Interactable best = null;
                foreach (Interactable candidate in t.GetComponentsInParent<Interactable>())
                {
                    if (!candidate.isActiveAndEnabled || !IsUsable(candidate) || !candidate.CanInteractLocal(this)) continue;
                    Vector3 at = candidate.PointFor(hit.point);
                    float range = candidate.InteractRange;
                    if ((at - eyePos).sqrMagnitude > range * range) continue;
                    if (best == null || candidate.Priority > best.Priority) { best = candidate; point = at; }
                }
                return best;
            }
            return null;
        }

        /// <summary>
        /// Nothing between origin and the point, skipping us and what we hold. The first thing hit may be the target
        /// itself. Used by the prompt (owner) and by the server.
        /// </summary>
        private bool CanSee(Vector3 origin, Interactable target, Vector3 point) => CanSee(origin, target, point, out _);

        private bool CanSee(Vector3 origin, Interactable target, Vector3 point, out Collider blocker)
        {
            blocker = null;
            Vector3 toPoint = point - origin;
            float distance = toPoint.magnitude;
            if (distance < 0.001f) return true;

            var hits = Physics.RaycastAll(origin, toPoint / distance, distance, reachBlockers,
                                          QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            foreach (var hit in hits)
            {
                Transform t = OwnerOf(hit.collider);
                if (t.IsChildOf(transform)) continue;
                if (_held != null && t.IsChildOf(_held.transform)) continue;
                if (t.GetComponentInParent<NetworkObject>() == target.NetworkObject) return true;
                blocker = hit.collider;
                return false;
            }
            return true;
        }

        /// <summary>
        /// What a collider is part of: itself, or for physics kept outside its body (a downed character's physics
        /// skeleton, on the host) the body it belongs to.
        /// </summary>
        private static Transform OwnerOf(Collider c)
        {
            BodyLink link = c.GetComponentInParent<BodyLink>();
            return link != null && link.Body is Component body ? body.transform : c.transform;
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