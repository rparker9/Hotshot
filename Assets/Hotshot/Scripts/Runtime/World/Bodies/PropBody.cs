using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// A prop's IWorldBody: a crate, a test body. Every Rigidbody on it or under it, as one thing. Put it beside the
    /// NetworkObject of anything loose, or shots and blasts can't push it.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PropBody : NetBehaviour, IWorldBody
    {
        private Rigidbody[] _bodies = new Rigidbody[0];

        public float Mass => WorldBodies.MassOf(_bodies);

        public Vector3 Center
        {
            get
            {
                Vector3 sum = Vector3.zero;
                float mass = 0f;
                foreach (Rigidbody body in _bodies)
                {
                    sum += body.worldCenterOfMass * body.mass;
                    mass += body.mass;
                }
                return mass > 0f ? sum / mass : transform.position;
            }
        }

        private void Awake()
        {
            _bodies = GetComponentsInChildren<Rigidbody>(true);
            if (_bodies.Length == 0)
                Debug.LogError($"[PropBody] {name}: no Rigidbody on it or under it, so nothing can push it. Add one.", this);
        }

        public void ServerPush(Vector3 push, Vector3 point, ForceMode mode, bool knockDown = false)
        {
            if (!RequireServer()) return;
            JointedPush.Push(_bodies, push, point, mode);
        }

        /// <summary>Nothing: a prop has no control to lose.</summary>
        public void ServerStun(float seconds) { }
    }
}
