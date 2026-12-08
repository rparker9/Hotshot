using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.Player
{
    /// <summary>
    /// The ragdoll's phases, and the only place that switches between them.
    ///
    ///   Up ──knockdown──▶ Down ──settled──▶ GettingUp ──blend done──▶ Up
    ///                       ▲                    │
    ///                       └──── knocked down again (other machines only: they can lag a whole get-up)
    ///
    /// SetPhase runs the old phase's Exit, then the new phase's Enter. Everything a phase turns on or off (the
    /// motor, the Animator, bone physics and colliders, the camera, the root, the eyes, the hitbox) is in those
    /// two, never elsewhere, so a switch can't half-happen. Any other switch is a bug and is refused loudly.
    ///
    /// CheckInvariants (editor and development builds) checks every frame that the body really is in the state
    /// its phase says, and logs an error once per broken rule per phase.
    /// </summary>
    public sealed partial class PlayerRagdoll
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
                Debug.LogError($"[PlayerRagdoll] {name}: refused to go from {_phase} to {next} " +
                               $"({(IsOwner ? "owner" : "other machine")}). That switch shouldn't happen.", this);
                return;
            }

            Phase previous = _phase;
            Exit(previous, next);
            _phase = next;
            _phaseFrame = Time.frameCount;
            _phaseStartTime = Time.time;
            _reported.Clear();
            Enter(next);
        }

        private bool IsAllowed(Phase from, Phase to) => (from, to) switch
        {
            (Phase.Up, Phase.Down) => true,
            (Phase.Down, Phase.GettingUp) => true,
            (Phase.GettingUp, Phase.Up) => true,
            (Phase.GettingUp, Phase.Down) => !IsOwner,   // the owner only goes down from Up
            _ => false,
        };

        // ============================================================
        // EXIT
        // ============================================================

        private void Exit(Phase phase, Phase next)
        {
            if (phase == Phase.Down)
            {
                // Straight back into your eyes on the ground: they rise with the body as it blends up.
                if (IsOwner && _player.Camera != null) _player.Camera.ClearThirdPerson(cut: true);
            }
        }

        // ============================================================
        // ENTER
        // ============================================================

        private void Enter(Phase phase)
        {
            switch (phase)
            {
                case Phase.Down: EnterDown(); break;
                case Phase.GettingUp: EnterGettingUp(); break;
                case Phase.Up: EnterUp(); break;
            }
        }

        /// <summary>The animation stops. Owner: the bones go limp with the launch. Others: they take the owner's pose.</summary>
        private void EnterDown()
        {
            if (_animator != null) _animator.enabled = false;

            if (IsOwner)
            {
                _player.Movement.ForgetPlatform();   // our own launch velocity replaces the deck's momentum
                _player.Motor.BaseVelocity = Vector3.zero;
                _player.Motor.enabled = false;

                foreach (Collider c in _colliders) c.enabled = true;
                foreach (Rigidbody body in _bodies)
                {
                    body.isKinematic = false;
                    body.linearVelocity = _launch;
                    body.angularVelocity = Vector3.zero;
                }
                _downTime = _stillTime = 0f;
                OwnerSyncPose(force: true);
            }
            else
            {
                // Knocked down again before a get-up's hold let go: the network has the root again.
                _holdingRoot = false;
                ApplyPose(_state.Value, 1f);   // start exactly on the owner's pose (no physics here)
            }
        }

        /// <summary>
        /// Freeze the fallen pose, put the root at the get-up spot, hand the body back to the animation. LateTick
        /// then blends from the fallen pose into it.
        /// </summary>
        private void EnterGettingUp()
        {
            for (int i = 0; i < _bodies.Length; i++) _fallenRot[i] = _bodies[i].transform.localRotation;
            _fallenPelvisPos = pelvis.position;
            _fallenPelvisRot = pelvis.rotation;

            foreach (Rigidbody body in _bodies) body.isKinematic = true;
            foreach (Collider c in _colliders) c.enabled = false;

            if (IsOwner)
            {
                _player.Motor.enabled = true;
                _player.Motor.SetPosition(_getUpPos);
                _player.Motor.BaseVelocity = Vector3.zero;
                OwnerSetUp(_getUpPos);
            }
            else
            {
                HoldRoot(_state.Value.GetUpPos);
            }

            // The root just jumped to the body; without this the eyes (and your view, and reach on the server)
            // would ease across the gap from where the root was.
            if (_player.Sightline != null) _player.Sightline.SnapEyes();
            if (_animator != null) _animator.enabled = true;
            _blend = 0f;
        }

        /// <summary>Back to normal: the hitbox goes back to its place on the body.</summary>
        private void EnterUp()
        {
            if (_hitbox != null) _hitbox.SetLocalPositionAndRotation(_hitboxLocalPos, _hitboxLocalRot);
        }

        // ============================================================
        // INVARIANTS (editor and development builds)
        // ============================================================

        /// <summary>Every frame: is the body really in the state its phase says? Logs each broken rule once per phase.</summary>
        [System.Diagnostics.Conditional("UNITY_EDITOR"), System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
        private void CheckInvariants()
        {
            bool animatorOn = _animator == null || _animator.enabled;
            bool owner = IsOwner;

            switch (_phase)
            {
                case Phase.Up:
                    Expect(animatorOn, "the Animator on");
                    Expect(AllBodies(kinematic: true), "every bone kinematic");
                    Expect(AllColliders(on: false), "every bone collider off");
                    Expect(!_holdingRoot || !owner, "the owner never holding its own root");
                    break;

                case Phase.Down:
                    Expect(!animatorOn, "the Animator off");
                    Expect(!_player.IsSeated, "not seated");
                    if (owner)
                    {
                        Expect(AllBodies(kinematic: false), "every bone simulated (not kinematic)");
                        Expect(AllColliders(on: true), "every bone collider on");
                        Expect(_player.Motor == null || !_player.Motor.enabled, "the character motor off");
                    }
                    else
                    {
                        Expect(AllBodies(kinematic: true), "every bone kinematic (only the owner simulates)");
                        Expect(AllColliders(on: false), "every bone collider off (only the owner collides)");
                        Expect(!_holdingRoot, "the root not held");
                    }
                    break;

                case Phase.GettingUp:
                    Expect(animatorOn, "the Animator on");
                    Expect(AllBodies(kinematic: true), "every bone kinematic");
                    Expect(AllColliders(on: false), "every bone collider off");
                    if (owner) Expect(_player.Motor == null || _player.Motor.enabled, "the character motor on");
                    else Expect(_holdingRoot, "the root held at the get-up spot");
                    break;
            }
        }

        private void Expect(bool ok, string rule)
        {
            if (ok || !_reported.Add(rule)) return;
            _invariantErrors++;
            Debug.LogError($"[PlayerRagdoll] {name} ({(IsOwner ? "owner" : "other machine")}): in {_phase} " +
                           $"(for {Time.time - _phaseStartTime:0.00}s) expected {rule}, and it isn't.", this);
        }

        private bool AllBodies(bool kinematic)
        {
            foreach (Rigidbody body in _bodies) if (body.isKinematic != kinematic) return false;
            return true;
        }

        private bool AllColliders(bool on)
        {
            foreach (Collider c in _colliders) if (c.enabled != on) return false;
            return true;
        }
    }
}
