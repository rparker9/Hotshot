using UnityEngine;
using Hotshot.Core;
using Hotshot.World;

namespace Hotshot.Characters
{
    /// <summary>
    /// The character as something in the world that can be pushed (IWorldBody).
    ///  - Standing: weak pushes do nothing; enough of them at once (Knock Over Speed), or a blast, puts them down, thrown
    ///    at that speed. Nothing is sent to the owner, whose controller moves them: down, the server has the body.
    ///  - Down: the physics skeleton takes it.
    ///  - Seated: nothing. The vehicle takes the push.
    ///  - Getting up: nothing, like every other knockdown.
    /// </summary>
    public sealed partial class CharacterRagdoll : IWorldBody
    {
        [Header("Knocked down: pushes")]
        [Tooltip("Pushed this hard (m/s) within about half a second, a standing character goes down. Higher = steadier on " +
                 "their feet. Blasts always knock down.")]
        [Unit("m/s")][SerializeField, Min(0.1f)] private float knockOverSpeed = 4f;

        private PushMeter _pushed;

        public float Mass => PhysicsMass;

        public Vector3 Center => pelvis != null ? pelvis.position : transform.position;

        public void ServerPush(Vector3 push, Vector3 point, ForceMode mode, bool knockDown = false)
        {
            if (!_ready || !RequireServer()) return;

            switch (_phase)
            {
                case Phase.Down:
                    JointedPush.Push(_phys, push, point, mode);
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
    }
}
