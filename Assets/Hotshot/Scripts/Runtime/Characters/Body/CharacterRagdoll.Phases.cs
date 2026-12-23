using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.Characters
{
    /// <summary>
    /// The ragdoll's phases, and the only place that switches between them.
    ///
    ///   Up ──knockdown──▶ Down ──settled──▶ GettingUp ──blend done──▶ Up
    ///                       ▲                    │
    ///                       └──── knocked down again (not the server: others can lag a whole get-up)
    ///   Any of them ──died──▶ Dead ──respawned (server)──▶ GettingUp (a teleport)
    ///   Down is held (no getting up) while CharacterLife keeps a downed player down.
    ///
    /// SetPhase runs the old phase's Exit, then the new phase's Enter. Everything a phase turns on or off (the
    /// motor, the Animator, the physics skeleton, the camera, the eyes) is in those two, never elsewhere, so a
    /// switch can't half-happen. Any other switch is a bug and is refused loudly.
    ///
    /// CheckInvariants (editor and development builds) checks every frame that the body really is in the state
    /// its phase says, and logs an error once per broken rule per phase.
    /// </summary>
    public sealed partial class CharacterRagdoll
    {
        private int _phaseFrame;                 // Time.frameCount when the current phase started
        private float _phaseStartTime;
        private readonly HashSet<string> _reported = new();
        private int _invariantErrors;

        private void SetPhase(Phase next)
        {
            if (next == _phase) return;
            if (!IsAllowed(_phase, next))
            {
                Debug.LogError($"[CharacterRagdoll] {name}: refused to go from {_phase} to {next} " +
                               $"({Role}). That switch shouldn't happen.", this);
                return;
            }

            Phase from = _phase;
            Exit(from, next);
            _phase = next;
            _phaseFrame = Time.frameCount;
            _phaseStartTime = Time.time;
            _reported.Clear();
            Enter(next, from);
        }

        private bool IsAllowed(Phase from, Phase to) => (from, to) switch
        {
            (Phase.Up, Phase.Down) => true,
            (Phase.Down, Phase.GettingUp) => true,
            (Phase.GettingUp, Phase.Up) => true,
            (Phase.GettingUp, Phase.Down) => !IsServer || _keptDown,   // the server only knocks down from Up, or keeps the downed down
            (_, Phase.Dead) => true,
            (Phase.Dead, Phase.GettingUp) => true,   // respawned
            (Phase.Dead, Phase.Down) => !IsServer,   // others: respawned and knocked down again before they saw it
            _ => false,
        };

        // ============================================================
        // EXIT
        // ============================================================

        private void Exit(Phase phase, Phase next)
        {
            if (phase is Phase.Down or Phase.Dead && next != Phase.Dead)   // dying: the camera stays on the body
            {
                // Straight back into your eyes on the ground: they rise with the body as it blends up.
                if (_player.IsLocal && _player.View != null) _player.View.ClearThirdPerson(cut: true);
            }
        }

        // ============================================================
        // ENTER
        // ============================================================

        private void Enter(Phase phase, Phase from)
        {
            switch (phase)
            {
                case Phase.Down:
                case Phase.Dead: EnterLimp(from); break;
                case Phase.GettingUp: EnterGettingUp(); break;
                case Phase.Up: EnterUp(); break;
            }
        }

        /// <summary>
        /// Down or dead. The animation stops. Server: the physics skeleton takes over from the pose the body has now,
        /// launched, and the character drops what it carries. Others: the bones play back the server's pose. Owner: the
        /// controller stops (the body moves the root now). Dying while down changes none of that: the body carries on.
        /// </summary>
        private void EnterLimp(Phase from)
        {
            bool carryOn = from == Phase.Down;
            if (_animator != null) _animator.enabled = false;

            if (IsOwner)
            {
                _player.Movement.ForgetPlatform();   // the knockdown's launch replaces the deck's momentum
                _player.Motor.BaseVelocity = Vector3.zero;
                _player.Motor.enabled = false;
            }

            if (IsServer)
            {
                if (!carryOn) PhysicsOnAt(_launch, _impactPoint, _push);
                _downTime = _stillTime = 0f;
                _restSent = false;
                _limpWatchFresh = true;   // CharacterRagdoll.Impacts.cs: the launch isn't an impact
                ServerSetDown();
                if (_player.Interaction != null) _player.Interaction.ServerDrop();   // the load spills
            }
            else
            {
                if (!carryOn) RemoteStartPose();
                if (_phase == Phase.Dead && _poses.Count == 0) AskForPoseServerRpc();   // joined late: a body at rest sends nothing
            }
        }

        /// <summary>
        /// Freeze the fallen pose, switch the physics off, start the controller (the root followed the body, so
        /// it's right there), hand the body back to the animation. LateTick then blends from the fallen pose.
        /// </summary>
        private void EnterGettingUp()
        {
            if (IsServer) CopyPhysicsToBones();   // the very last physics pose
            for (int i = 0; i < _bones.Length; i++) _fallenRot[i] = _bones[i].localRotation;
            _fallenPelvisPos = pelvis.position;
            _fallenPelvisRot = pelvis.rotation;
            PhysicsOff();

            // Where: the server decided; everyone else reads it from the synced phase.
            Vector3 spot;
            bool teleported;
            if (IsServer)
            {
                spot = _getUpPos;
                teleported = _getUpTeleported;
                _getUpTeleported = false;
                ServerSetUp(spot, teleported);
            }
            else
            {
                spot = _state.Value.GetUpPos;
                teleported = _state.Value.Teleported;
            }

            if (IsOwner && !_player.IsSeated)
            {
                _player.Motor.enabled = true;
                _player.Motor.SetPosition(spot);   // usually a short step: the root followed the body
                _player.Motor.BaseVelocity = Vector3.zero;
                if (teleported) OwnerTeleportRoot(spot);   // far: others snap, not slide across the map
            }

            // The eyes are smoothed relative to the root; start them on the head, not easing in from it.
            if (_player.Sightline != null) _player.Sightline.SnapEyes();
            if (_animator != null) _animator.enabled = true;
            _blend = teleported ? 1f : 0f;   // a teleport has nothing to blend from
        }

        /// <summary>Back to normal. Nothing to switch: GettingUp already did it all.</summary>
        private void EnterUp() { }

        /// <summary>
        /// Straight to Up from anything, skipping the rules: for leaving the network (despawn), so nothing is left
        /// tumbling and the body is whole if the object is ever reused. Not a get-up: no blend, nothing synced.
        /// </summary>
        private void ResetToUp()
        {
            PhysicsOff();
            if (_animator != null) _animator.enabled = true;
            if (IsLimp && _player.IsLocal && _player.View != null) _player.View.ClearThirdPerson(cut: true);
            _phase = Phase.Up;
            ServerOutOfWorld = false;
            _keptDown = false;
            _getUpTeleported = false;
            _stun.Clear();
            _frozen = false;
            _poses.Clear();
        }

        // ============================================================
        // INVARIANTS (editor and development builds)
        // ============================================================

        /// <summary>Every frame: is the body really in the state its phase says? Logs each broken rule once per phase.</summary>
        private void CheckInvariants()
        {
            bool animatorOn = _animator == null || _animator.enabled;
            bool owner = IsOwner;

            switch (_phase)
            {
                case Phase.Up:
                    Expect(animatorOn, "the Animator on");
                    Expect(!PhysicsOn, "the physics skeleton off");
                    break;

                case Phase.Down:
                case Phase.Dead:
                    Expect(!animatorOn, "the Animator off");
                    Expect(!_player.IsSeated, "not seated (the server refuses seats while down)");
                    if (IsServer)
                    {
                        Expect(PhysicsOn, "the physics skeleton on");
                        Expect(AllPhysics(simulated: true), "every physics bone simulated, with its collider on");
                    }
                    else
                    {
                        Expect(!PhysicsOn, "the physics skeleton off (only the server simulates)");
                    }
                    if (owner)
                    {
                        Expect(_player.Motor == null || !_player.Motor.enabled, "the character motor off");
                        Expect(RootGap() < MaxRootGap, $"the root within {MaxRootGap} m of the body (it follows it)");
                    }
                    break;

                case Phase.GettingUp:
                    Expect(animatorOn, "the Animator on");
                    Expect(!PhysicsOn, "the physics skeleton off");
                    if (owner && !_player.IsSeated)
                        Expect(_player.Motor == null || _player.Motor.enabled, "the character motor on");
                    break;
            }
        }

        private void Expect(bool ok, string rule)
        {
            if (ok || !_reported.Add(rule)) return;
            _invariantErrors++;
            Debug.LogError($"[CharacterRagdoll] {name} ({Role}): in {_phase} " +
                           $"(for {Time.time - _phaseStartTime:0.00}s) expected {rule}, and it isn't.", this);
        }

        // A body flying fast moves this far in a physics step or two before the root catches up.
        private const float MaxRootGap = 1.5f;

        /// <summary>How far (m, flat) the root is from the pelvis.</summary>
        private float RootGap()
        {
            Vector3 gap = pelvis.position - transform.position;
            gap.y = 0f;
            return gap.magnitude;
        }

        private bool AllPhysics(bool simulated)
        {
            foreach (Rigidbody body in _phys) if (body.isKinematic == simulated) return false;
            foreach (Collider c in _physColliders) if (c.enabled != simulated) return false;
            return true;
        }
    }
}
