using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// Knocks the character down as a ragdoll, then stands them back up.
    ///
    /// Phases (CharacterRagdoll.Phases.cs, the only place that switches them):
    ///   Up        - normal: the Animator drives the body; the physics skeleton is off.
    ///   Down      - limp: the server simulates the physics skeleton and its visible bones copy it; every other
    ///               machine (the owner too) plays back the server's pose. The owner: no input but looking, and
    ///               the camera orbits the body.
    ///   GettingUp - the controller is back and the bones blend from where they fell into the animation.
    ///
    /// The SERVER decides and simulates every knockdown: it simulates the vehicles, so it checks hits against the
    /// real truck and the ragdoll touches the real truck, and every machine sees the truck and the body with the
    /// same delay. The owner only reports hard landings (its controller is the only one that knows). The files:
    ///   CharacterRagdoll.cs           tunables for the fall and get-up, setup, the per-step and per-frame drivers
    ///   CharacterRagdoll.Triggers.cs  what knocks you down (vehicle hits, thrown from a deck, hard landings)
    ///   CharacterRagdoll.Phases.cs    switching phases, and the invariants checked every frame
    ///   CharacterRagdoll.Skeleton.cs  the separate physics skeleton built from the Ragdoll Wizard's setup
    ///   CharacterRagdoll.Safety.cs    ground queries, room to stand, last safe place, out of the world
    ///   CharacterRagdoll.Net.cs       the synced phase (server-written), catching up to it, what the server checks
    ///   CharacterRagdoll.Pose.cs      the pose stream while down, and its playback on other machines
    ///   CharacterRagdoll.Body.cs      being pushed: shots, blasts, fields (IWorldBody)
    ///   CharacterRagdoll.Skewered.cs  held by a spear, and struggling free
    ///   CharacterRagdoll.Debug.cs     the F3 readout line
    ///
    /// While down, the owner moves the character's root along the ground under the body it's shown (the server's
    /// pose) every physics step, so the root, the NetworkTransform, the hitbox and the eyes stay with the body.
    /// On a server-owned character (the host's own player, every NPC), owner and server are the same machine, and it follows its own physics.
    ///
    /// Setup: run the Ragdoll Wizard on the body's bones (Pelvis = Hips); add a "Ragdoll" physics layer that
    /// collides with the world and vehicles but not with Player or Hitbox.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class CharacterRagdoll : NetBehaviour
    {
        [Header("Body")]
        [Tooltip("The hips bone (the Ragdoll Wizard's Pelvis). Empty = the humanoid Animator's Hips.")]
        [SerializeField] private Transform pelvis;
        [Tooltip("Physics layer for the bone colliders. Must collide with the world and vehicles, not with Player.")]
        [SerializeField] private string ragdollLayer = "Ragdoll";

        [Header("Knocked down: how the body flies")]
        [Tooltip("Spin (rad/s) per m/s of the push, when the push lands off the body's middle (a bumper at the " +
                 "legs sweeps them forward and the upper body back). Without it, everything flies as one stiff piece.")]
        [SerializeField, Min(0f)] private float tumblePerSpeed = 0.35f;
        [Tooltip("Most spin (rad/s) a knockdown can start with.")]
        [SerializeField, Min(0f)] private float maxTumble = 12f;
        [Tooltip("Each limb gets a random extra velocity of this share of the launch speed, so arms and legs flail " +
                 "on the way instead of holding the pose they were hit in.")]
        [SerializeField, Range(0f, 1f)] private float flailPerSpeed = 0.2f;
        [Tooltip("Random extra spin (rad/s) per limb.")]
        [SerializeField, Min(0f)] private float flailSpin = 6f;

        [Header("Getting up")]
        [Unit("s")][SerializeField, Min(0f)] private float minDownTime = 1f;
        [Tooltip("Up anyway after this long, settled or not.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float maxDownTime = 4f;
        [Tooltip("The pelvis moving slower than this (m/s)...")]
        [Unit("m/s")][SerializeField, Min(0f)] private float settleSpeed = 0.4f;
        [Tooltip("...for this long counts as settled.")]
        [Unit("s")][SerializeField, Min(0f)] private float settleTime = 0.5f;
        [Tooltip("Seconds to blend from the fallen pose back into the animation.")]
        [Unit("s")][SerializeField, Min(0.01f)] private float blendTime = 0.3f;

        [Header("Camera while down")]
        [Unit("m")][SerializeField, Min(0.5f)] private float orbitDistance = 4f;
        [Unit("m")][SerializeField] private float orbitHeight = 0.6f;

        private enum Phase { Up, Down, GettingUp, Dead }

        private CharacterRoot _player;
        private Animator _animator;
        private float _hipHeight;          // hips above the root when standing (bind pose)
        private bool _ready;

        private Phase _phase = Phase.Up;
        private float _downTime, _stillTime;
        private float _pinnedUntil;        // server: no getting up before this (Time.time): something holds it down
        private bool _keptDown;            // server: downed (CharacterLife): no getting up until revived
        private Vector3 _launch;           // server: the velocity the next knockdown starts with...
        private Vector3 _impactPoint;      // ...where it was pushed (world)...
        private Vector3 _push;             // ...and which way, how hard (m/s), at that point
        private Vector3 _getUpPos;         // server: where the next get-up puts the root...
        private bool _getUpTeleported;     // ...and whether that's a teleport (somewhere else entirely)

        // Getting up: the fallen pose, blended out
        private Quaternion[] _fallenRot = new Quaternion[0];
        private Vector3 _fallenPelvisPos;
        private Quaternion _fallenPelvisRot;
        private float _blend;

        /// <summary>Knocked down, getting up or dead: no input but looking.</summary>
        public bool IsDown => _phase != Phase.Up;

        /// <summary>Limp: down or dead. The animation is off (CharacterRoot skips the body's animation steps).</summary>
        public bool IsLimp => _phase is Phase.Down or Phase.Dead;

        /// <summary>Dead: limp, it never gets up by itself (CharacterLife decides, and respawns players).</summary>
        public bool IsDead => _phase == Phase.Dead;

        /// <summary>SERVER: dead or kept down, and the body has fallen out of the world.</summary>
        public bool ServerOutOfWorld { get; private set; }

        /// <summary>The visible pelvis (the Hips): where the body is, standing or down, on every machine.</summary>
        public Transform Pelvis => pelvis;

        /// <summary>SERVER: the physics pelvis while it's down (simulated, so it can be pushed and dragged), else null.</summary>
        public Rigidbody ServerDownPelvis => _ready && IsServer && IsLimp ? PhysPelvis : null;

        /// <summary>The mass of the whole physics skeleton (kg).</summary>
        public float PhysicsMass
        {
            get
            {
                float total = 0f;
                foreach (Rigidbody body in _phys) total += body.mass;
                return total;
            }
        }

        /// <summary>SERVER: something has hold of it: it doesn't get up for at least this long from now.</summary>
        public void ServerPinDown(float seconds)
        {
            if (IsServer) _pinnedUntil = Mathf.Max(_pinnedUntil, Time.time + seconds);
        }

        // ============================================================
        // SETUP
        // ============================================================

        private void Awake()
        {
            _player = GetComponent<CharacterRoot>();
            _animator = GetComponentInChildren<Animator>();
            if (pelvis == null && _animator != null && _animator.isHuman)
                pelvis = _animator.GetBoneTransform(HumanBodyBones.Hips);

            if (pelvis == null)
            {
                Debug.LogError($"[CharacterRagdoll] {name}: no Pelvis (and no humanoid Animator to find the Hips). No ragdoll.", this);
                return;
            }
            // The Ragdoll Wizard's setup on the visible bones (parents come before children; the pelvis first).
            Rigidbody[] authored = pelvis.GetComponentsInChildren<Rigidbody>(true);
            if (authored.Length < 2 || authored[0].transform != pelvis)
            {
                Debug.LogError($"[CharacterRagdoll] {name}: the body has no ragdoll. Run GameObject > 3D Object > Ragdoll on " +
                               "its bones (Pelvis = Hips).", this);
                return;
            }
            int layer = LayerMask.NameToLayer(ragdollLayer);
            if (layer < 0)
                Debug.LogError($"[CharacterRagdoll] {name}: there's no '{ragdollLayer}' layer. Add it in Tags and Layers; the " +
                               "physics bones stay on Default until then.", this);

            InitTriggers();
            if (!BuildPhysicsSkeleton(authored, layer)) return;
            FinishHitboxes();   // CharacterRagdoll.Hitboxes.cs
            _fallenRot = new Quaternion[_bones.Length];
            _hipHeight = Mathf.Max(0f, pelvis.position.y - transform.position.y);
            _ready = true;
        }

        public override void OnNetworkSpawn()
        {
            if (!_ready) return;
            if (IsOwner && _player.Movement != null) ListenToMovement(true);
            if (IsServer) _lastSafePos = transform.position;
            else _knockdowns = _state.Value.Knockdowns;   // knockdowns before we joined aren't "missed"
            // A late joiner who finds this character already down catches up in the first LateTick (RemoteReconcile).
        }

        public override void OnNetworkDespawn()
        {
            if (!_ready) return;
            if (IsOwner && _player.Movement != null) ListenToMovement(false);
            ResetToUp();   // leaving while down: nothing left tumbling, and a clean body if it's ever reused
        }

        public override void OnDestroy()
        {
            DestroyPhysicsSkeleton();   // it's not under the character, so it doesn't go with it by itself
            base.OnDestroy();
        }

        // ============================================================
        // EVERY PHYSICS STEP
        // ============================================================

        private void FixedUpdate()
        {
            if (!_ready || !IsSpawned) return;
            float dt = Time.fixedDeltaTime;

            if (IsServer)
            {
                switch (_phase)
                {
                    case Phase.Up:
                        RememberSafePlace();      // CharacterRagdoll.Safety.cs
                        ServerCheckTriggers(dt);  // CharacterRagdoll.Triggers.cs
                        if (_phase == Phase.Up) GoLimpIfStunned();   // CharacterRagdoll.Body.cs
                        if (_phase == Phase.Up) FallIfFrozen();      // CharacterRagdoll.Frozen.cs
                        break;

                    case Phase.Down:
                        if (_keptDown)            // downed: CharacterLife decides what happens, out of the world included
                        {
                            ServerOutOfWorld = BelowWorld;
                            break;
                        }
                        if (OutOfWorld()) break;  // CharacterRagdoll.Safety.cs
                        ServerCheckLimpImpact();  // CharacterRagdoll.Impacts.cs
                        if (_phase != Phase.Down || _keptDown) break;   // it downed or killed them
                        _downTime += dt;
                        _stillTime = PhysPelvis.linearVelocity.magnitude < settleSpeed ? _stillTime + dt : 0f;
                        StayDownWhileStunned();   // CharacterRagdoll.Body.cs
                        if (_downTime >= minDownTime && (_stillTime >= settleTime || _downTime >= maxDownTime)
                            && Time.time >= _pinnedUntil && !_stun.IsOn && !_frozen)
                            ServerGetUp();
                        break;

                    case Phase.Dead:
                        ServerOutOfWorld = BelowWorld;
                        break;
                }
                MatchIce();   // CharacterRagdoll.Frozen.cs
            }

            // The owner moves the root (its NetworkTransform) with the body, wherever the body is simulated.
            if (IsOwner && IsLimp) FollowBody();
        }

        // ============================================================
        // DOWN AND UP (server)
        // ============================================================

        /// <summary>
        /// SERVER: go limp now, launched at this velocity, pushed at this point (world) by this velocity change
        /// (which sets the tumble). Ignored while already down or seated.
        /// </summary>
        public void ServerKnockDown(Vector3 launch, Vector3 impactPoint, Vector3 push)
        {
            if (!_ready || !IsServer || !IsSpawned || _phase != Phase.Up || _player.IsSeated) return;

            _launch = launch;
            _impactPoint = impactPoint;
            _push = push;
            _struggles = 0;
            _knockdowns++;                 // a new knockdown: other machines can tell it from the last one
            SetPhase(Phase.Down);
        }

        /// <summary>
        /// SERVER: dead: limp for good, whatever it was doing. Standing or getting up, it drops at the speed it had;
        /// already down, it just never gets up. Not while seated: get them out first (CharacterLife does).
        /// </summary>
        public void ServerDie()
        {
            if (!_ready || !RequireServer() || !IsSpawned || _phase == Phase.Dead) return;
            if (_player.IsSeated)
            {
                Debug.LogError($"[CharacterRagdoll] {name}: ServerDie while seated. Take them out of the seat first.", this);
                return;
            }
            if (_phase != Phase.Down)
            {
                _launch = _phase == Phase.Up ? StandingVelocity() : Vector3.zero;
                _impactPoint = Center;
                _push = Vector3.zero;
                _knockdowns++;   // a new body to show: other machines drop any poses from the last knockdown
            }
            SetPhase(Phase.Dead);
        }

        /// <summary>
        /// SERVER: downed (CharacterLife): limp, and no getting up until ServerRevive. Standing, they drop at the speed
        /// they had; getting up, they fall back; already down, they just stay. Not while seated: get them out first.
        /// </summary>
        public void ServerKeepDown()
        {
            if (!_ready || !RequireServer() || !IsSpawned || _phase == Phase.Dead) return;
            if (_player.IsSeated)
            {
                Debug.LogError($"[CharacterRagdoll] {name}: ServerKeepDown while seated. Take them out of the seat first.", this);
                return;
            }
            _keptDown = true;
            if (_phase == Phase.Down) return;
            _launch = _phase == Phase.Up ? StandingVelocity() : Vector3.zero;
            _impactPoint = Center;
            _push = Vector3.zero;
            _knockdowns++;
            SetPhase(Phase.Down);
        }

        /// <summary>SERVER: revived: up now from where they lie (no waiting to settle).</summary>
        public void ServerRevive()
        {
            if (!_ready || !RequireServer()) return;
            _keptDown = false;
            _stun.Clear();
            _pinnedUntil = 0f;
            if (_phase == Phase.Down) ServerGetUp();
        }

        /// <summary>
        /// SERVER: dead, back on their feet at this spot (on the ground there, where there's room), snapping, no
        /// blend. Standing (no body to get up from): just moved there.
        /// </summary>
        public void ServerRespawn(Vector3 at)
        {
            if (!_ready || !RequireServer()) return;
            _keptDown = false;
            _stun.Clear();
            _pinnedUntil = 0f;
            ServerOutOfWorld = false;
            if (!IsLimp)
            {
                _player.Movement.ServerTeleport(at);
                return;
            }
            Vector3 ground = GroundUnder(at);
            _getUpPos = FindStandingSpot(ground, out Vector3 free) ? free : ground;
            _getUpTeleported = true;
            SetPhase(Phase.GettingUp);
        }

        /// <summary>
        /// SERVER: up again at the pelvis, on the ground, where there's room to stand (pushed out of walls and
        /// vehicles, or a free spot nearby). No room anywhere near: the last place they stood safely (a teleport).
        /// </summary>
        private void ServerGetUp()
        {
            Vector3 spot = GroundUnder(PhysPelvis.position);
            if (FindStandingSpot(spot, out Vector3 free))
            {
                _getUpPos = free;
            }
            else
            {
                Debug.LogWarning($"[CharacterRagdoll] {name}: no room to stand up near {spot}. Up at the last safe " +
                                 $"place, {_lastSafePos}.", this);
                _getUpPos = _lastSafePos;
                _getUpTeleported = true;
            }
            SetPhase(Phase.GettingUp);
        }

        /// <summary>
        /// OWNER, every physics step while down: the root goes to the ground under the body as this machine shows
        /// it (its own physics on the host, the server's pose played back on a client).
        /// </summary>
        private void FollowBody() => transform.position = GroundUnder(IsServer ? PhysPelvis.position : pelvis.position);

        /// <summary>
        /// OWNER client, every frame while down: the root to the ground under the pose just shown. The pelvis is a
        /// child of the root, so it's put back where the pose put it.
        /// </summary>
        private void KeepRootUnderShownBody()
        {
            pelvis.GetPositionAndRotation(out Vector3 pos, out Quaternion rot);
            FollowBody();
            pelvis.SetPositionAndRotation(pos, rot);
        }

        // ============================================================
        // EVERY FRAME (CharacterRoot calls this, in its frame order)
        // ============================================================

        /// <summary>Per-frame presentation. CharacterRoot calls this, in its frame order.</summary>
        internal void LateTick()
        {
            if (!_ready) return;
            if (!IsServer) RemoteReconcile();   // match the server's phase (CharacterRagdoll.Net.cs)

            switch (_phase)
            {
                case Phase.Down:
                case Phase.Dead:
                    if (IsServer)
                    {
                        CopyPhysicsToBones();   // the visible body shows the physics one
                        ServerSendLimpPose();   // once per network tick; a body at rest, once (CharacterRagdoll.Pose.cs)
                    }
                    else
                    {
                        RemoteFollowPose(Time.deltaTime);
                        if (IsOwner) KeepRootUnderShownBody();   // now, not next physics step: the pose may have just jumped
                    }

                    if (_player.IsLocal && _player.View != null)
                        _player.View.SetThirdPerson(pelvis.position + Vector3.up * orbitHeight, orbitDistance, cut: true,
                                                      ignoreRoot: _physRoot);   // not our own limbs
                    break;

                case Phase.GettingUp:
                    // Pull the body from the fallen pose toward what the animation posed this frame. On the frame
                    // the phase started the animation may not have run yet (other machines switch here, in
                    // LateTick), so that frame shows the fallen pose exactly.
                    if (Time.frameCount != _phaseFrame)
                        _blend = Mathf.Min(1f, _blend + Time.deltaTime / blendTime);
                    float t = _blend * _blend * (3f - 2f * _blend);
                    for (int i = 1; i < _bones.Length; i++)   // 0 is the pelvis, placed below
                    {
                        Transform bone = _bones[i];
                        bone.localRotation = Quaternion.Slerp(_fallenRot[i], bone.localRotation, t);
                    }
                    pelvis.SetPositionAndRotation(Vector3.Lerp(_fallenPelvisPos, pelvis.position, t),
                                                  Quaternion.Slerp(_fallenPelvisRot, pelvis.rotation, t));

                    if (_blend >= 1f) SetPhase(Phase.Up);
                    break;
            }

            CheckInvariants();
        }
    }
}
