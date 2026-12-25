using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// Put on anything solid to make it a bounce pad: whatever lands, walks or rolls onto it is thrown straight up to the
    /// same height, whatever it weighs, keeping its speed across the ground. It counts for every collider on this object
    /// and its children.
    ///
    /// Who does the throw depends on who moves the thing:
    ///  - a character on its feet: CharacterMovement, on its owner's machine, from what's under its feet. KCC sets its
    ///    own velocity every step, so a push from here would do nothing. Landing on the pad never hurts them;
    ///  - everything else (IWorldBody: props, ragdolls, claimants, vehicles): the server, here, when it touches the top;
    ///  - a vehicle's wheels: VehicleWheel asks for it. They feel for the ground with casts and never collide.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BouncePad : MonoBehaviour
    {
        [Tooltip("How high (m) it throws things above the pad. Higher = also a harder landing: on ordinary ground, a " +
                 "character's fall hurts from about 2.3 m and knocks them down from about 5.4 m.")]
        [Unit("m")][SerializeField, Min(0.1f)] private float height = 4f;

        private const float Again = 0.1f;   // s: the same thing isn't thrown twice within this (several parts touching)

        private readonly Dictionary<IWorldBody, float> _thrown = new();   // server: when each was last thrown
        private float _lastThrow;

        /// <summary>How fast (m/s) something has to leave the pad to rise to its height against this gravity (m/s²).</summary>
        public float SpeedAgainst(float gravity) => Mathf.Sqrt(2f * Mathf.Abs(gravity) * height);

        /// <summary>The pad this collider belongs to, or null. A switched off pad is ordinary ground.</summary>
        public static BouncePad Of(Collider collider)
        {
            if (collider == null) return null;
            BouncePad pad = collider.GetComponentInParent<BouncePad>();
            return pad != null && pad.isActiveAndEnabled ? pad : null;
        }

        /// <summary>SERVER, physics step: throw this up, unless it's already on its way.</summary>
        public void ServerThrow(IWorldBody body)
        {
            float speed = SpeedAgainst(Physics.gravity.y);
            float rising = body.Velocity.y;
            if (rising > speed * 0.5f) return;

            float now = Time.fixedTime;
            if (now - _lastThrow > Again) _thrown.Clear();
            if (_thrown.TryGetValue(body, out float last) && now - last <= Again) return;
            _thrown[body] = _lastThrow = now;

            // At its middle, so it goes up as it is instead of being flipped.
            body.ServerPush(Vector3.up * (speed - rising), body.Center, ForceMode.VelocityChange);
        }

        /// <summary>Something touched the pad, or still does. Only the server moves bodies, and only the top throws.</summary>
        private void OnTouched(Collision collision)
        {
            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer) return;
            Rigidbody other = collision.rigidbody;
            if (other == null || other.isKinematic) return;   // the ground; a character on its feet; a holstered or fixed thing

            ContactPoint contact = collision.GetContact(0);
            if (Of(contact.thisCollider) != this) return;     // the pad is part of something bigger, touched elsewhere
            IWorldBody body = WorldBodies.Of(collision.collider);
            if (body == null || Mathf.Abs(contact.normal.y) < 0.3f || body.Center.y < contact.point.y) return;
            ServerThrow(body);
        }

        /// <summary>
        /// Unity reports a collision to the object with the collider (or its Rigidbody), not to the pad above it: this
        /// sits there and passes it on. Added by the pad.
        /// </summary>
        private sealed class Surface : MonoBehaviour
        {
            public BouncePad Pad;
            private void OnCollisionEnter(Collision collision) => Pad.OnTouched(collision);
            private void OnCollisionStay(Collision collision) => Pad.OnTouched(collision);
        }

        private void Start()   // not Awake: with Start, the Inspector shows the tick box that switches a pad off
        {
            var listening = new HashSet<GameObject>();
            foreach (Collider part in GetComponentsInChildren<Collider>(true))
            {
                if (part.isTrigger) continue;
                Rigidbody body = part.GetComponentInParent<Rigidbody>(true);
                GameObject at = body != null ? body.gameObject : part.gameObject;
                if (listening.Add(at)) at.AddComponent<Surface>().Pad = this;
            }
            if (listening.Count > 0) return;
            Debug.LogError($"[BouncePad] {name}: nothing solid to land on. Add a collider to it (or a child) with Is Trigger off.", this);
        }

        /// <summary>Selected: how high things get.</summary>
        private void OnDrawGizmosSelected()
        {
            if (!TryGetComponent(out Collider solid)) solid = GetComponentInChildren<Collider>();
            if (solid == null) return;
            Bounds bounds = solid.bounds;
            Vector3 from = new(bounds.center.x, bounds.max.y, bounds.center.z);
            Vector3 top = from + Vector3.up * height;
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(from, top);
            Gizmos.DrawWireCube(top, new Vector3(1f, 0f, 1f));
        }
    }
}
