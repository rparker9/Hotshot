using System.Collections.Generic;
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
        private readonly FrozenBodies _ice = new();
        private PropPoseSync _pose;   // only a jointed prop has one

        public float Mass => WorldBodies.MassOf(_bodies);

        public Vector3 Center => _bodies.Length > 0 ? WorldBodies.CenterOf(_bodies) : transform.position;

        public Vector3 Velocity => WorldBodies.VelocityOf(_bodies);

        private void Awake()
        {
            _bodies = GetComponentsInChildren<Rigidbody>(true);
            TryGetComponent(out _pose);
            if (_bodies.Length == 0)
                Debug.LogError($"[PropBody] {name}: no Rigidbody on it or under it, so nothing can push it. Add one.", this);
        }

        public void ServerPush(Vector3 push, Vector3 point, ForceMode mode, bool knockDown = false)
        {
            if (!RequireServer()) return;
            JointedPush.Push(_bodies, push, point, mode);
        }

        public void ServerSpin(Vector3 change)
        {
            if (!RequireServer()) return;
            JointedPush.Spin(_bodies, change);
        }

        /// <summary>Nothing: a prop has no control to lose.</summary>
        public void ServerStun(float seconds) { }

        public Rigidbody ServerSkewer(Collider hit, Vector3 velocity)
        {
            if (!RequireServer()) return null;
            Rigidbody part = hit.attachedRigidbody;
            if (part == null || part.isKinematic || System.Array.IndexOf(_bodies, part) < 0) return null;   // kinematic: being carried
            JointedPush.Push(_bodies, velocity - Velocity, Center, ForceMode.VelocityChange);
            return part;
        }

        public int ServerHeld(bool pinned, Rigidbody on = null)
        {
            if (_pose != null) _pose.ServerRide(on);
            return 0;
        }

        public void ServerSetFrozen(bool frozen)
        {
            if (!RequireServer()) return;
            if (!frozen)
            {
                _ice.Thaw();
                return;
            }
            var colliders = new List<Collider>();
            foreach (Collider part in GetComponentsInChildren<Collider>())
                if (part.attachedRigidbody != null && System.Array.IndexOf(_bodies, part.attachedRigidbody) >= 0) colliders.Add(part);
            _ice.Freeze(_bodies, colliders);
        }
    }
}
