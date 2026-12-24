using System;
using System.Collections.Generic;
using KinematicCharacterController;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Actors;
using Hotshot.Combat;
using Hotshot.Core;
using Hotshot.Vehicles;

namespace Hotshot.Characters
{
    /// <summary>
    /// Marks a component that runs only on the machine that controls the character (its owner): a player's aim
    /// on their machine, an NPC's aim and brain on the server. A plain MonoBehaviour with no network code:
    /// CharacterRoot switches it on for the owner and leaves it off everywhere else. Do setup in OnEnable and
    /// cleanup in OnDisable.
    ///
    /// Leave these components unticked (disabled) in the prefab. Unity runs OnEnable as soon as the character is
    /// created, before anyone knows who owns it, so an enabled one would start on every machine.
    /// </summary>
    public interface IOwnerOnly { }

    /// <summary>
    /// Marks a component that runs only for a person playing this character, on their machine: input, the
    /// camera. Like IOwnerOnly (switched on by CharacterRoot, unticked in the prefab), but only when the
    /// character is player-controlled: never for an NPC, even on the server that owns it. An NPC that has one
    /// gets an error and the part stays off.
    /// </summary>
    public interface ILocalPlayerOnly { }

    /// <summary>
    /// THE CHARACTER: a player or an NPC (claude/character-system.md). One per character prefab, on the
    /// root. Start here: everything about a character is reachable from it. Player-only parts (input, camera)
    /// live in the Hotshot.Player assembly and are optional; shared code reaches the camera only through View.
    ///
    ///   Parts       Movement, Aim, Sightline, Shooting, Riding... every shared part, found once.
    ///   Brain       the ICharacterBrain on this object (PlayerInputRouter for a player, an NPC brain on the server). Every frame, wherever
    ///               it's switched on, its intent goes to CharacterControl, which applies it to the parts.
    ///   IsLocal     "is this me?": a person plays this character (its brain is player-controlled) on this
    ///               machine. Never true for an NPC, even on the server that owns it. Asked here, nowhere else.
    ///               (IsOwner alone means "this machine controls it": the player's, or the server for an NPC.)
    ///   Synced state (below) the values every machine needs. The network values are private: read the plain
    ///               properties and events, write through the methods, which say who may write:
    ///                 Motion (OWNER writes, CharacterMovement, every frame): movement and aim, as one CharacterMotion.
    ///                 Held   (SERVER writes, CharacterInteraction): the object in the character's hands.
    ///                 Seat   (SERVER writes, VehicleSeating through ISeatOccupant): which vehicle seat, if any.
    ///   Switching   IOwnerOnly parts (aim) on for the owner; ILocalPlayerOnly parts (input, camera) on only
    ///               when IsLocal; both off elsewhere.
    ///   Spawning    tells the parts that aren't networked themselves (sightline, animation, weapon pose) when
    ///               the character spawns and despawns.
    ///   Frame order Update: the brain decides, CharacterControl applies it (before the parts' own Updates, so
    ///               they see this frame's intent). LateUpdate: every part's per-frame presentation in one
    ///               fixed order. Those two methods ARE the frame: read them to know what happens when.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-90)]   // Update: before the parts. LateUpdate: after KCC's interpolation (-100), before the HUD (100)
    public sealed partial class CharacterRoot : NetBehaviour, ISeatOccupant
    {
        // ============================================================
        // PARTS
        // ============================================================

        // Found on first use, so they work from any component's Awake, whatever order Unity runs them in.
        private CharacterMovement _movement;
        private CharacterAim _aim;
        private CharacterSightline _sightline;
        private CharacterLocomotionAnimation _locomotion;
        private CharacterUpperBodyAnimation _upperBody;
        private CharacterFootstepSounds _footsteps;
        private CharacterShooting _shooting;
        private CharacterLoadout _loadout;
        private CharacterWeaponPose _weaponPose;
        private CharacterWeaponFx _weaponFx;
        private CharacterInteraction _interaction;
        private CharacterRiding _riding;
        private CharacterRagdoll _ragdoll;
        private CharacterHitReaction _hitReaction;
        private Health _health;
        private CharacterLife _life;
        private KinematicCharacterMotor _motor;

        // ============================================================
        // PART ACCESSORS
        // ============================================================

        public CharacterMovement Movement => Part(ref _movement);
        public CharacterAim Aim => Part(ref _aim);
        public CharacterSightline Sightline => Part(ref _sightline);
        public CharacterLocomotionAnimation Locomotion => Part(ref _locomotion);
        public CharacterUpperBodyAnimation UpperBody => Part(ref _upperBody);
        public CharacterFootstepSounds Footsteps => Part(ref _footsteps);
        public CharacterShooting Shooting => Part(ref _shooting);
        public CharacterLoadout Loadout => Part(ref _loadout);
        public CharacterWeaponPose WeaponPose => Part(ref _weaponPose);
        public CharacterWeaponFx WeaponFx => Part(ref _weaponFx);
        public CharacterInteraction Interaction => Part(ref _interaction);
        public CharacterRiding Riding => Part(ref _riding);
        public CharacterRagdoll Ragdoll => Part(ref _ragdoll);
        public CharacterHitReaction HitReaction => Part(ref _hitReaction);
        public Health Health => Part(ref _health);
        public CharacterLife Life => Part(ref _life);
        public KinematicCharacterMotor Motor => Part(ref _motor);

        /// <summary>
        /// Gets the component stored in <paramref name="field"/>, retrieving it from the current GameObject if the
        /// field is <see langword="null"/>.
        /// </summary>
        /// <typeparam name="T">The component type to retrieve.</typeparam>
        /// <param name="field">A reference to the component field to retrieve or populate.</param>
        /// <returns>The component stored in <paramref name="field"/>, or the component retrieved from the current GameObject.</returns>
        private T Part<T>(ref T field) where T : Component
        {
            if (field == null) field = GetComponent<T>();
            return field;
        }

        private ICharacterView _view;

        /// <summary>
        /// The view of a person playing this character (their camera), or null: an NPC has none, and on other
        /// machines it's switched off. The camera lives in the Player assembly; shared code only sees this.
        /// </summary>
        public ICharacterView View => _view ??= GetComponent<ICharacterView>();

        // ============================================================
        // BRAIN (decides) AND CONTROL (applies)
        // ============================================================

        private ICharacterBrain _brain;
        private CharacterControl _control;

        /// <summary>What decides what this character does: the player's input, or an AI. Null if there's none.</summary>
        public ICharacterBrain Brain => _brain ??= GetComponent<ICharacterBrain>();

        /// <summary>
        /// Every frame, wherever the brain is switched on (the player's input: on the owner): ask it, then apply
        /// its intent. Runs before the parts' own Updates (this component's execution order), so the motor, the
        /// gun and the interaction see this frame's intent.
        /// </summary>
        private void Update()
        {
            if (Brain is not Behaviour brain || !brain.isActiveAndEnabled) return;
            _control ??= new CharacterControl(this);
            float dt = Time.deltaTime;
            var intent = Brain.Think(dt);
            _control.Tick(intent, dt);
        }

        /// <summary>A person plays this character on this machine: it's "me". Never true for an NPC. False until spawned.</summary>
        public bool IsLocal => IsSpawned && IsOwner && IsPlayerControlled;

        /// <summary>A person plays this character (its brain says so); false for an NPC, or with no brain.</summary>
        public bool IsPlayerControlled => Brain != null && Brain.IsPlayerControlled;

        /// <summary>What the HUD calls them: "Player 1" (the host), "Player 2"..., or an NPC's object name.</summary>
        public string DisplayName => IsPlayerControlled ? $"Player {OwnerClientId + 1}" : name.Replace("(Clone)", "");

        // ============================================================
        // FRAME ORDER
        // ============================================================

        /// <summary>
        /// Every part's per-frame presentation, in order. Each step reads what the steps before it produced.
        /// A part that's off here (owner-only ones on other machines, disabled ones) is skipped.
        /// </summary>
        private void LateUpdate()
        {
            // 1. Where the body is: on a deck (the owner's own, or a remote copy on our copy of the deck), in a seat.
            if (On(Movement)) Movement.LateTick();
            if (On(Riding)) Riding.LateTick();

            // 2. Where you're looking (recoil settles).
            if (On(Aim)) Aim.LateTick();

            // 3. The body, after the Animator: legs and look, then the upper body around the gun, then hit flinches.
            //    Limp (ragdoll): physics has the body, so the animation steps are skipped.
            bool limp = Ragdoll != null && Ragdoll.IsLimp;
            if (!limp && On(Locomotion)) Locomotion.LateTick();
            if (!limp && On(Sightline)) Sightline.HeadAimTick();      // the head's target, for the next animation pass
            if (!limp && On(UpperBody)) UpperBody.LateTick();
            if (On(HitReaction))
            {
                if (limp) HitReaction.ResetFlinch();
                else HitReaction.LateTick();   // the chest flinches from hits, after it's posed
            }

            // 3b. Ragdoll: while down, the hitbox follows the body and your camera orbits it; getting up, the
            //     fallen pose blends into the animation.
            if (On(Ragdoll)) Ragdoll.LateTick();

            // 4. The eyes, from the posed head. Everything below sees from here.
            if (On(Sightline)) Sightline.LateTick();

            // 5. Your camera at the eyes (stabilized on foot, with speed effects), then the gun and hands.
            if (View is Behaviour view && view.isActiveAndEnabled) View.LateTick();
            if (On(WeaponPose))
            {
                if (limp) WeaponPose.LimpTick();   // the gun rides on the hand while the body is physics
                else WeaponPose.LateTick();
            }
        }

        private static bool On(Behaviour part) => part != null && part.isActiveAndEnabled;

        // ============================================================
        // OWNER-ONLY AND LOCAL-PLAYER-ONLY PARTS
        // ============================================================

        private readonly List<Behaviour> _ownerOnly = new();
        private readonly List<Behaviour> _localOnly = new();

        /// <summary>The components only the owner runs (for the Inspector and debugging).</summary>
        public IReadOnlyList<Behaviour> OwnerOnlyParts => _ownerOnly;

        /// <summary>The components only a person playing this character runs (for the Inspector and debugging).</summary>
        public IReadOnlyList<Behaviour> LocalPlayerOnlyParts => _localOnly;

        private void Awake()
        {
            Collect<IOwnerOnly>(_ownerOnly);
            Collect<ILocalPlayerOnly>(_localOnly);
        }

        /// <summary>Finds the marked parts and makes sure they start off (see IOwnerOnly).</summary>
        private void Collect<TMarker>(List<Behaviour> into)
        {
            foreach (TMarker marked in GetComponentsInChildren<TMarker>(true))
            {
                if (marked is not Behaviour behaviour) continue;
                into.Add(behaviour);

                if (behaviour.enabled)
                {
                    Debug.LogError($"[CharacterRoot] {name}: {behaviour.GetType().Name} is enabled in the prefab. " +
                                   "Untick it: it may already have started on a machine that doesn't own this character.",
                                   behaviour);
                    behaviour.enabled = false;
                }
            }
        }

        // ============================================================
        // MOTION (owner writes; every machine reads)
        // ============================================================

        private const NetworkVariableReadPermission Everyone = NetworkVariableReadPermission.Everyone;

        private readonly NetworkVariable<CharacterMotion> _motion =
            new(CharacterMotion.Default, Everyone, NetworkVariableWritePermission.Owner);
        private readonly NetworkVariable<NetworkObjectReference> _held =
            new(default, Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<NetworkObjectReference> _seatVehicle =
            new(default, Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<int> _seatIndex =
            new(-1, Everyone, NetworkVariableWritePermission.Server);

        /// <summary>Movement input, speed, aim and states (grounded, jumping, crouching, sprinting). Owner writes it
        /// every frame; other machines animate the body, aim the head and pose the gun from it.</summary>
        public CharacterMotion Motion => _motion.Value;

        public Vector2 MoveInput => _motion.Value.Move;
        public float Speed => _motion.Value.Speed;
        public bool IsGrounded => _motion.Value.Grounded;
        public bool IsJumping => _motion.Value.Jumping;
        public bool IsCrouching => _motion.Value.Crouching;
        public bool IsSprinting => _motion.Value.Sprinting;
        public float AimYaw => _motion.Value.AimYaw;
        public float AimPitch => _motion.Value.AimPitch;

        public Vector3 AimDirection => Quaternion.Euler(AimPitch, AimYaw, 0f) * Vector3.forward;
        public Quaternion BodyRotation => Quaternion.Euler(0f, AimYaw, 0f);

        public void OwnerSetMotion(in CharacterMotion motion)
        {
            if (!RequireOwner()) return;
            _motion.Value = motion;
        }

        // ============================================================
        // HELD OBJECT (server writes; every machine reads)
        // ============================================================

        /// <summary>Every machine: the held object changed (null = hands empty). Not raised for the value at spawn:
        /// read Held then.</summary>
        public event Action<NetworkObject> HeldChanged;

        /// <summary>The object in the character's hands, or null.</summary>
        public NetworkObject Held => _held.Value.TryGet(out NetworkObject obj) ? obj : null;

        public bool IsHolding => Held != null;

        public void ServerSetHeldObject(NetworkObject heldObj)
        {
            if (!RequireServer()) return;
            _held.Value = heldObj != null ? new NetworkObjectReference(heldObj) : default;
        }

        public void ServerClearHeldObject()
        {
            if (!RequireServer()) return;
            _held.Value = default;
        }

        // ============================================================
        // KNOCKED DOWN (the owner decides; the server refuses requests while it lasts)
        // ============================================================

        /// <summary>
        /// SERVER: true, with a warning, if this character is knocked down (ragdoll), so a request from them should
        /// be refused. The owner's input is already blocked while down; this catches requests sent just before
        /// (still in flight) and anything that slips past.
        /// </summary>
        public bool ServerRefuseWhileDown(string request)
        {
            if (Ragdoll == null || !Ragdoll.IsDownSynced) return false;
            Debug.LogWarning($"[CharacterRoot] SERVER refused {request} from {name} (client {OwnerClientId}): " +
                             (Ragdoll.IsDead ? "dead." : "knocked down."), this);
            return true;
        }

        // ============================================================
        // SEAT (server writes; every machine reads)
        // ============================================================

        public bool IsSeated => _seatIndex.Value >= 0;

        /// <summary>Which seat of the vehicle, or -1 when not seated.</summary>
        public int SeatIndex => _seatIndex.Value;

        /// <summary>The seats of the vehicle the character is in, or null (not seated, or not spawned here yet).</summary>
        public VehicleSeating SeatVehicle =>
            TryGetVehicle(out NetworkObject vehicle) ? vehicle.GetComponent<VehicleSeating>() : null;

        // ---- ISeatOccupant (Vehicles writes and reads the seat through this) ----
        public int CurrentSeatIndex => _seatIndex.Value;

        public bool TryGetVehicle(out NetworkObject vehicle)
        {
            vehicle = null;
            return IsSeated && _seatVehicle.Value.TryGet(out vehicle) && vehicle != null;
        }

        public void ServerSetSeat(NetworkObject vehicle, int seatIndex)
        {
            if (!RequireServer()) return;
            _seatVehicle.Value = new NetworkObjectReference(vehicle);
            _seatIndex.Value = seatIndex;
        }

        public void ServerClearSeat()
        {
            if (!RequireServer()) return;
            _seatIndex.Value = -1;
            _seatVehicle.Value = default;
        }

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private CharacterDebugSubject _debug;

        public override void OnNetworkSpawn()
        {
            _held.OnValueChanged += OnHeldValueChanged;

            if (Brain == null)
                Debug.LogError($"[CharacterRoot] {name}: no brain (a component implementing ICharacterBrain, e.g. " +
                               "PlayerInputRouter). Nothing will control this character.", this);
            else if (Brain is not Behaviour)
                Debug.LogError($"[CharacterRoot] {name}: the brain ({Brain.GetType().Name}) isn't a component, so it " +
                               "can't be switched on or off. Nothing will control this character.", this);
            if (Health != null && Life == null)
                Debug.LogWarning($"[CharacterRoot] {name}: a Health but no CharacterLife, so it can't die: at 0 it keeps going. Add " +
                                 "CharacterLife (on the Character prefab).", this);
            if (Movement == null)
                Debug.LogError($"[CharacterRoot] {name}: no CharacterMovement. The character can't move or publish its aim.", this);

            // The parts that aren't networked themselves learn about spawning from here, in this order.
            if (Sightline != null) Sightline.OnPlayerSpawned();
            if (Locomotion != null) Locomotion.OnPlayerSpawned();
            if (UpperBody != null) UpperBody.OnPlayerSpawned();
            if (WeaponPose != null) WeaponPose.OnPlayerSpawned();

            _debug = new CharacterDebugSubject(this);
            DebugSubjects.Add(this, _debug);   // the debug overlay (F3)
            ActorRegistry.Add(this);           // what AI can see

            if (!IsOwner) return;

            // The machine that controls this character: its aim (and an NPC's brain).
            foreach (Behaviour behaviour in _ownerOnly)
                if (behaviour != null) behaviour.enabled = true;

            if (IsPlayerControlled)
            {
                // A person plays it, here: "my player". Input and camera on.
                LocalPlayer.Register(NetworkObject);
                foreach (Behaviour behaviour in _localOnly)
                    if (behaviour != null) behaviour.enabled = true;
            }
            else if (_localOnly.Count > 0)
            {
                var names = new List<string>();
                foreach (Behaviour behaviour in _localOnly) if (behaviour != null) names.Add(behaviour.GetType().Name);
                Debug.LogError($"[CharacterRoot] {name}: not player-controlled (brain: " +
                               $"{(Brain != null ? Brain.GetType().Name : "none")}), but it has player-only parts: " +
                               $"{string.Join(", ", names)}. They stay off; remove them from this prefab.", this);
            }
        }

        public override void OnNetworkDespawn()
        {
            _held.OnValueChanged -= OnHeldValueChanged;
            DebugSubjects.Remove(_debug);
            ActorRegistry.Remove(this);

            // Let the switched parts clean up (cursor, fallback camera...) before the character goes away.
            foreach (Behaviour behaviour in _localOnly)
                if (behaviour != null) behaviour.enabled = false;
            foreach (Behaviour behaviour in _ownerOnly)
                if (behaviour != null) behaviour.enabled = false;

            if (WeaponPose != null) WeaponPose.OnPlayerDespawned();
            if (Sightline != null) Sightline.OnPlayerDespawned();

            if (IsOwner && IsPlayerControlled) LocalPlayer.Unregister(NetworkObject);
        }

        private void OnHeldValueChanged(NetworkObjectReference previous, NetworkObjectReference current) =>
            HeldChanged?.Invoke(current.TryGet(out NetworkObject obj) ? obj : null);
    }
}
