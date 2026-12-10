using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// An arm that has been shot off: it falls, thrashes about less and less, sinks into the ground and goes.
    /// Visual only: every machine drops its own.
    /// </summary>
    [RequireComponent(typeof(ClaimantArm))]
    public sealed class SeveredArm : MonoBehaviour
    {
        private const float LifeTime = 8f;
        private const float SinkAfter = 6f;
        private const float Gravity = 14f;
        private const float GroundGap = 0.08f;   // m: half an arm's thickness

        private ClaimantArm _arm;
        private LayerMask _ground;
        private Vector3 _root, _rootVelocity, _hand, _handVelocity;
        private float _age, _nextTwitch;

        /// <summary>Leave a copy of this arm behind, moving like this.</summary>
        public static void Drop(ClaimantArm from, Vector3 velocity, Material material, LayerMask ground)
        {
            var dropped = new GameObject($"Severed {from.name}");
            dropped.transform.position = from.Root;

            var arm = dropped.AddComponent<ClaimantArm>();
            arm.Setup(from.Length, Vector3.up, material);
            arm.Place(from.Hand);

            var severed = dropped.AddComponent<SeveredArm>();
            severed._arm = arm;
            severed._ground = ground;
            severed._root = from.Root;
            severed._hand = from.Hand;
            severed._rootVelocity = velocity + Vector3.up * 3f;
            severed._handVelocity = velocity + Vector3.up * 1f;
        }

        private void LateUpdate()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (dt <= 0f) return;
            _age += dt;
            if (_age > LifeTime)
            {
                Destroy(gameObject);
                return;
            }

            if (_age > _nextTwitch)
            {
                _nextTwitch = _age + Random.Range(0.1f, 0.5f);
                float strength = 5f * Mathf.Clamp01(1f - _age / SinkAfter);
                _handVelocity += Vector3.up * strength + Random.insideUnitSphere * strength;
            }

            Move(ref _root, ref _rootVelocity, dt);
            Move(ref _hand, ref _handVelocity, dt);
            StayJoined();

            transform.position = _root;
            _arm.Place(_hand);
            _arm.Tick(dt);
        }

        private void Move(ref Vector3 point, ref Vector3 velocity, float dt)
        {
            if (FallToGround(ref point, ref velocity, _ground, dt))
                point.y -= Mathf.Max(0f, _age - SinkAfter) * 0.2f;
        }

        /// <summary>One end of a limp arm: it falls, and drags along the ground. True while it's on the ground.</summary>
        internal static bool FallToGround(ref Vector3 point, ref Vector3 velocity, LayerMask ground, float dt)
        {
            velocity += Vector3.down * (Gravity * dt);
            point += velocity * dt;

            if (!Physics.Raycast(point + Vector3.up * 2f, Vector3.down, out RaycastHit hit, 2f + GroundGap, ground,
                                 QueryTriggerInteraction.Ignore)) return false;
            point.y = hit.point.y + GroundGap;
            velocity.y = Mathf.Max(0f, velocity.y);
            velocity *= Mathf.Exp(-3f * dt);
            return true;
        }

        /// <summary>The two ends can't be further apart than the arm is long.</summary>
        private void StayJoined()
        {
            Vector3 along = _hand - _root;
            float tooFar = along.magnitude - _arm.Length;
            if (tooFar <= 0f) return;

            Vector3 way = along.normalized;
            _root += way * (tooFar * 0.5f);
            _hand -= way * (tooFar * 0.5f);
            float parting = Vector3.Dot(_handVelocity - _rootVelocity, way);
            if (parting <= 0f) return;
            _rootVelocity += way * (parting * 0.5f);
            _handVelocity -= way * (parting * 0.5f);
        }
    }
}