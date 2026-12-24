using UnityEngine;
using Hotshot.Combat;

namespace Hotshot.Claimants
{
    /// <summary>
    /// One capsule that bullets can hit, stretched between two points every frame. The Health on the claimant finds
    /// it through its Hitbox, the same as on a character.
    ///
    /// It has its own kinematic body so it can be moved straight away. A collider that only follows its transform
    /// waits for the next physics step, and at speed that's half a metre behind the tentacle you're aiming at.
    /// </summary>
    public sealed class ClaimantHitbox
    {
        private const string LayerName = "Hitbox";

        // Each machine moves its own tentacles, so the server's can be a swing away from the one that was shot.
        private const float ServerTolerance = 2f;   // m

        private readonly Rigidbody _body;
        private readonly CapsuleCollider _capsule;

        /// <summary>The Hitbox a hit reports, to tell which part was hit.</summary>
        public Hitbox Hitbox { get; }

        /// <param name="part">The knot (Body) or a tentacle.</param>
        public ClaimantHitbox(Transform parent, string name, float radius, Hitbox.BodyPart bodyPart = Hitbox.BodyPart.Body)
        {
            var part = new GameObject(name);
            part.transform.SetParent(parent, false);

            int layer = LayerMask.NameToLayer(LayerName);
            if (layer >= 0) part.layer = layer;
            else Debug.LogError($"[ClaimantHitbox] There's no '{LayerName}' layer, so bullets may miss the claimant.", parent);

            _body = part.AddComponent<Rigidbody>();
            _body.isKinematic = true;
            _capsule = part.AddComponent<CapsuleCollider>();
            _capsule.direction = 2;   // along its z
            _capsule.radius = radius;
            Hitbox = part.AddComponent<Hitbox>();
            Hitbox.Configure(bodyPart, 1f, ServerTolerance);
        }

        /// <summary>How thick it is (m). Grows with the claimant.</summary>
        public float Radius
        {
            get => _capsule.radius;
            set => _capsule.radius = value;
        }

        /// <summary>Shootable or not (a part that's gone).</summary>
        public void SetActive(bool on)
        {
            if (_body.gameObject.activeSelf != on) _body.gameObject.SetActive(on);
        }

        /// <summary>Stretch it between two points (world).</summary>
        public void Span(Vector3 from, Vector3 to)
        {
            Vector3 along = to - from;
            float length = along.magnitude;
            Vector3 middle = (from + to) * 0.5f;
            Quaternion rotation = length > 0.001f ? Quaternion.LookRotation(along) : Quaternion.identity;

            _capsule.height = length + _capsule.radius * 2f;
            _body.transform.SetPositionAndRotation(middle, rotation);
            _body.position = middle;
            _body.rotation = rotation;
        }
    }
}