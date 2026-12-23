using UnityEngine;
using Hotshot.Core;
using Hotshot.World;

namespace Hotshot.Characters
{
    /// <summary>
    /// The character as something in the world that can be pushed (IWorldBody).
    ///  - Standing: weak pushes do nothing; enough of them at once (Knock Over Speed), or a blast, puts them down, thrown
    ///    at that speed. Nothing is sent to the owner, whose controller moves them: down, the server has the body.
    ///    Shots don't come through here: they shove characters their own way (CharacterRagdoll.Shots.cs: stagger).
    ///  - Down: the physics skeleton takes it.
    ///  - Seated: nothing. The vehicle takes the push.
    ///  - Getting up: nothing, like every other knockdown.
    /// Stunned: limp, with the speed they had, until it wears off. Seated: nothing, the vehicle is what's stunned.
    /// </summary>
    public sealed partial class CharacterRagdoll : IWorldBody
    {
        [Header("Knocked down: pushes")]
        [Tooltip("Pushed this hard (m/s) within about half a second, a standing character goes down. Higher = steadier on " +
                 "their feet. Blasts always knock down.")]
        [Unit("m/s")][SerializeField, Min(0.1f)] private float knockOverSpeed = 4f;

        private PushMeter _pushed;
        private StunTimer _stun;

        public float Mass => PhysicsMass;

        public Vector3 Center => pelvis != null ? pelvis.position : transform.position;

        public bool IsInside => _player.IsSeated;

        /// <summary>CharacterRagdoll.Impacts.cs does.</summary>
        public bool HurtsItselfCrashing => true;

        public Vector3 Velocity => _phase switch
        {
            Phase.Down or Phase.Dead => WorldBodies.VelocityOf(_phys),
            Phase.Up => _rootVelocity,
            _ => Vector3.zero,   // getting up, on the spot
        };

        public void ServerPush(Vector3 push, Vector3 point, ForceMode mode, bool knockDown = false)
        {
            if (!_ready || !RequireServer()) return;

            switch (_phase)
            {
                case Phase.Down:
                case Phase.Dead:
                    PushLimp(push, point, mode);   // CharacterRagdoll.Impacts.cs
                    if (knockDown) _stillTime = 0f;
                    break;

                case Phase.Up when !_player.IsSeated:
                    Vector3 speed = WorldBodies.VelocityChange(push, mode, Mass);
                    Vector3 lately = _pushed.Add(speed);
                    if (!knockDown && lately.magnitude < knockOverSpeed) break;
                    _pushed.Reset();
                    Vector3 launch = knockDown ? speed : lately;
                    ServerKnockDown(launch, point, launch);
                    break;
            }
        }

        /// <summary>SERVER: down, the whole body turns; standing or seated, nothing.</summary>
        public void ServerSpin(Vector3 change)
        {
            if (!_ready || !RequireServer() || !IsLimp) return;
            JointedPush.Spin(_phys, change);
        }

        /// <summary>
        /// SERVER: limp for this long. Standing, they go down on the next physics step (GoLimpIfStunned); getting up, once
        /// they're up; already down, they stay down.
        /// </summary>
        public void ServerStun(float seconds)
        {
            if (!_ready || !RequireServer() || _player.IsSeated) return;
            _stun.Stun(seconds);
        }

        /// <summary>SERVER, every physics step while up: stunned, they drop where they are, carrying on at the speed they had.</summary>
        private void GoLimpIfStunned()
        {
            if (!_stun.IsOn || _player.IsSeated) return;
            ServerKnockDown(StandingVelocity(), Center, Vector3.zero);
        }

        /// <summary>SERVER, standing: how fast they're going, the deck under them included.</summary>
        private Vector3 StandingVelocity()
        {
            Vector3 velocity = _rootVelocity;   // a client's character: how its root moves, the deck it's on included
            Rigidbody deck = IsOwner ? StandingOn : null;
            if (deck != null) velocity += deck.GetPointVelocity(FeetPosition);   // ours: the controller leaves the deck out
            return velocity;
        }

        /// <summary>
        /// SERVER, every physics step while down: stunned or frozen, they don't settle, and Max Down Time waits. When it wears off
        /// they get up once they lie still, not in the middle of a fall.
        /// </summary>
        private void StayDownWhileStunned()
        {
            if (!_stun.IsOn && !_frozen) return;
            _stillTime = 0f;
            _downTime = Mathf.Min(_downTime, minDownTime);
        }
    }
}
