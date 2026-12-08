using System;
using System.Collections.Generic;
using KinematicCharacterController;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Combat;
using Hotshot.Core;
using Hotshot.Vehicles;
using Hotshot.Player;

namespace Hotshot.Characters
{
    /// <summary>
    /// Marks a component that only ever runs on the machine that owns the player: your input, your aim, your
    /// camera. It's a plain MonoBehaviour with no network code: CharacterRoot switches it on for the owner and leaves it
    /// off everywhere else. Do setup in OnEnable and cleanup in OnDisable.
    ///
    /// Leave these components unticked (disabled) in the prefab. Unity runs OnEnable as soon as the player is
    /// created, before anyone knows who owns it, so an enabled one would start on every machine.
    /// </summary>
    public interface IOwnerOnly { }

    /// <summary>
    /// THE CHARACTER: a player today, NPCs next (claude/npc-character-plan.md). One per character prefab, on the
    /// root. Start here: everything about a character is reachable from it. Player-only parts (input, camera,
    /// LocalPlayer) live in Characters/Player and become optional as the plan goes on.
    ///
    ///   Parts       Movement, Aim, Camera, Shooting, Riding... every player component, found once.
    ///   Brain       the ICharacterBrain on this object (the player's input; an AI later). Every frame, wherever
    ///               it's switched on, its intent goes to CharacterControl, which applies it to the parts.
    ///   IsLocal     true on the machine that owns this player ("is this me?"). Asked here, nowhere else.
    ///   Synced state (below) the values every machine needs. The network values are private: read the plain
    ///               properties and events, write through the methods, which say who may write:
    ///                 Motion (OWNER writes, PlayerMovement, every frame): movement and aim, as one PlayerMotion.
    ///                 Held   (SERVER writes, PlayerInteraction): the object in the player's hands.
    ///                 Seat   (SERVER writes, VehicleSeating through ISeatOccupant): which vehicle seat, if any.
    ///   Owner-only  switches the IOwnerOnly components (input, aim, camera) on for the owner, off elsewhere.
    ///   Spawning    tells the parts that aren't networked themselves (sightline, animation, weapon pose) when
    ///               the player spawns and despawns.
    ///   Frame order Update: the brain decides, CharacterControl applies it (before the parts' own Updates, so
    ///               they see this frame's intent). LateUpdate: every part's per-frame presentation in one
    ///               fixed order. Those two methods ARE the frame: read them to know what happens when.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-90)]   // Update: before the parts. LateUpdate: after KCC's interpolation (-100), before the HUD (100)
    public sealed class CharacterRoot : NetBehaviour, ISeatOccupant
    {
        // ============================================================
        // PARTS
        // ============================================================

        // Found on first use, so they work from any component's Awake, whatever order Unity runs them in.
        private PlayerMovement _movement;
        private PlayerInputRouter _input;
        private PlayerAim _aim;
        private PlayerCamera _camera;
        private PlayerSightline _sightline;
        private PlayerLocomotionAnimation _locomotion;
        private PlayerUpperBodyAnimation _upperBody;
        private PlayerFootstepSounds _footsteps;
        private PlayerShooting _shooting;
        private PlayerLoadout _loadout;
        private PlayerWeaponPose _weaponPose;
        private PlayerWeaponFx _weaponFx;
        private PlayerInteraction _interaction;
        private PlayerRiding _riding;
        private PlayerRagdoll _ragdoll;
        private Health _health;
        private KinematicCharacterMotor _motor;

        public PlayerMovement Movement => Part(ref _movement);
        public PlayerInputRouter InputRouter => Part(ref _input);
        public PlayerAim Aim => Part(ref _aim);
        public PlayerCamera Camera => Part(ref _camera);
        public PlayerSightline Sightline => Part(ref _sightline);
        public PlayerLocomotionAnimation Locomotion => Part(ref _locomotion);
        public PlayerUpperBodyAnimation UpperBody => Part(ref _upperBody);
        public PlayerFootstepSounds Footsteps => Part(ref _footsteps);
        public PlayerShooting Shooting => Part(ref _shooting);
        public PlayerLoadout Loadout => Part(ref _loadout);
        public PlayerWeaponPose WeaponPose => Part(ref _weaponPose);
        public PlayerWeaponFx WeaponFx => Part(ref _weaponFx);
        public PlayerInteraction Interaction => Part(ref _interaction);
        public PlayerRiding Riding => Part(ref _riding);
        public PlayerRagdoll Ragdoll => Part(ref _ragdoll);
        public Health Health => Part(ref _health);
        public KinematicCharacterMotor Motor => Part(ref _motor);

        private T Part<T>(ref T field) where T : Component
        {
            if (field == null) field = GetComponent<T>();
            return field;
        }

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
            _control.Tick(Brain.Think(dt), dt);
        }

        /// <summary>This machine owns this player: it's "me". False until spawned.</summary>
        public bool IsLocal => IsSpawned && IsOwner;

        // ============================================================
        // FRAME ORDER
        // ============================================================

        /// <summary>
        /// Every part's per-frame presentation, in order. Each step reads what the steps before it produced.
        /// A part that's off here (owner-only ones on other machines, disabled ones) is skipped.
        /// </summary>
        private void LateUpdate()
        {
            // 1. Where the body is: on a deck (yours, or another player's on our copy), in a seat.
            if (On(Movement)) Movement.LateTick();
            if (On(Riding)) Riding.LateTick();

            // 2. Where you're looking (recoil settles).
            if (On(Aim)) Aim.LateTick();

            // 3. The body, after the Animator: legs and look, then the upper body around the gun.
            //    Limp (ragdoll): physics has the body, so the animation steps are skipped.
            bool limp = Ragdoll != null && Ragdoll.IsLimp;
            if (!limp && On(Locomotion)) Locomotion.LateTick();
            if (!limp && On(Sightline)) Sightline.HeadAimTick();      // the head's target, for the next animation pass
            if (!limp && On(UpperBody)) UpperBody.LateTick();

            // 3b. Ragdoll: while down, the hitbox follows the body and your camera orbits it; getting up, the
            //     fallen pose blends into the animation.
            if (On(Ragdoll)) Ragdoll.LateTick();

            // 4. The eyes, from the posed head. Everything below sees from here.
            if (On(Sightline)) Sightline.LateTick();

            // 5. Your camera at the eyes (with bob and speed effects), then the gun and hands.
            if (On(Camera)) Camera.LateTick();
            if (On(WeaponPose))
            {
                if (limp) WeaponPose.LimpTick();   // the gun rides on the hand while the body is physics
                else WeaponPose.LateTick();
            }
        }

        private static bool On(Behaviour part) => part != null && part.isActiveAndEnabled;

        // ============================================================
        // OWNER-ONLY PARTS
        // ============================================================

        private readonly List<Behaviour> _ownerOnly = new();

        /// <summary>The components only the owner runs (for the Inspector and debugging).</summary>
        public IReadOnlyList<Behaviour> OwnerOnlyParts => _ownerOnly;

        private void Awake()
        {
            foreach (IOwnerOnly marked in GetComponentsInChildren<IOwnerOnly>(true))
            {
                if (marked is not Behaviour behaviour) continue;
                _ownerOnly.Add(behaviour);

                if (behaviour.enabled)
                {
                    Debug.LogError($"[CharacterRoot] {name}: {behaviour.GetType().Name} is enabled in the prefab. " +
                                   "Untick it: it may already have started on a machine that doesn't own this player.",
                                   behaviour);
                    behaviour.enabled = false;
                }
            }
        }

        // ============================================================
        // MOTION (owner writes; every machine reads)
        // ============================================================

        private const NetworkVariableReadPermission Everyone = NetworkVariableReadPermission.Everyone;

        private readonly NetworkVariable<PlayerMotion> _motion =
            new(PlayerMotion.Default, Everyone, NetworkVariableWritePermission.Owner);
        private readonly NetworkVariable<NetworkObjectReference> _held =
            new(default, Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<NetworkObjectReference> _seatVehicle =
            new(default, Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<int> _seatIndex =
            new(-1, Everyone, NetworkVariableWritePermission.Server);

        /// <summary>Movement input, speed, aim and states (grounded, jumping, crouching, sprinting). Owner writes it
        /// every frame; other machines animate the body, aim the head and pose the gun from it.</summary>
        public PlayerMotion Motion => _motion.Value;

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

        public void OwnerSetMotion(in PlayerMotion motion)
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

        /// <summary>The object in the player's hands, or null.</summary>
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
        /// SERVER: true, with a warning, if this player is knocked down (ragdoll), so a request from them should
        /// be refused. The owner's input is already blocked while down; this catches requests sent just before
        /// (still in flight) and anything that slips past.
        /// </summary>
        public bool ServerRefuseWhileDown(string request)
        {
            if (Ragdoll == null || !Ragdoll.IsDownSynced) return false;
            Debug.LogWarning($"[CharacterRoot] SERVER refused {request} from {name} (client {OwnerClientId}): knocked down.", this);
            return true;
        }

        // ============================================================
        // SEAT (server writes; every machine reads)
        // ============================================================

        public bool IsSeated => _seatIndex.Value >= 0;

        /// <summary>Which seat of the vehicle, or -1 when not seated.</summary>
        public int SeatIndex => _seatIndex.Value;

        /// <summary>The seats of the vehicle the player is in, or null (not seated, or not spawned here yet).</summary>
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

        public override void OnNetworkSpawn()
        {
            _held.OnValueChanged += OnHeldValueChanged;

            if (Brain == null)
                Debug.LogError($"[CharacterRoot] {name}: no brain (a component implementing ICharacterBrain, e.g. " +
                               "PlayerInputRouter). Nothing will control this character.", this);
            else if (Brain is not Behaviour)
                Debug.LogError($"[CharacterRoot] {name}: the brain ({Brain.GetType().Name}) isn't a component, so it " +
                               "can't be switched on or off. Nothing will control this character.", this);
            if (Movement == null)
                Debug.LogError($"[CharacterRoot] {name}: no PlayerMovement. The character can't move or publish its aim.", this);

            // The parts that aren't networked themselves learn about spawning from here, in this order.
            if (Sightline != null) Sightline.OnPlayerSpawned();
            if (Locomotion != null) Locomotion.OnPlayerSpawned();
            if (UpperBody != null) UpperBody.OnPlayerSpawned();
            if (WeaponPose != null) WeaponPose.OnPlayerSpawned();

            if (!IsOwner) return;
            LocalPlayer.Register(NetworkObject);
            foreach (Behaviour behaviour in _ownerOnly)
                if (behaviour != null) behaviour.enabled = true;
        }

        public override void OnNetworkDespawn()
        {
            _held.OnValueChanged -= OnHeldValueChanged;

            // Let owner-only parts clean up (cursor, fallback camera...) before the player goes away.
            foreach (Behaviour behaviour in _ownerOnly)
                if (behaviour != null) behaviour.enabled = false;

            if (WeaponPose != null) WeaponPose.OnPlayerDespawned();
            if (Sightline != null) Sightline.OnPlayerDespawned();

            if (IsOwner) LocalPlayer.Unregister(NetworkObject);
        }

        private void OnHeldValueChanged(NetworkObjectReference previous, NetworkObjectReference current) =>
            HeldChanged?.Invoke(current.TryGet(out NetworkObject obj) ? obj : null);
    }
}
