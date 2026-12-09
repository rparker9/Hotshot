using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Moves the claimant over the ground, keeping a place beside whatever it follows. This object is the
    /// point on the ground beneath the creature; ClaimantBody does the bounding above it.
    /// </summary>
    public sealed class ClaimantMotor : MonoBehaviour
    {
        private const float TeleportDistance = 5f;   // moved further than this in a frame: placed, not driven

        [Tooltip("What it runs beside.")]
        [SerializeField] private Transform follow;
        [Tooltip("Its place beside that (x right, z forward).")]
        [Unit("m")][SerializeField] private Vector3 offset = new(3.1f, 0f, -1.4f);
        [Tooltip("How hard it corrects when out of place (per second).")]
        [SerializeField, Min(0f)] private float catchUp = 1.6f;
        [Tooltip("The most speed it adds to catch up.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float maxCatchUp = 12f;
        [Tooltip("What it runs on. Leave vehicles out.")]
        [SerializeField] private LayerMask groundLayers = 1;

        private Vector3 _followPosition;

        /// <summary>Flat velocity (m/s).</summary>
        public Vector3 Velocity { get; private set; }

        private void OnEnable()
        {
            Velocity = Vector3.zero;
            if (follow == null)
                Debug.LogError($"[ClaimantMotor] {name}: nothing to Follow, so it won't move.", this);
            else
                _followPosition = follow.position;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (follow == null || dt <= 0f) return;   // reported in OnEnable

            Vector3 moved = follow.position - _followPosition;
            _followPosition = follow.position;
            if (moved.magnitude > TeleportDistance) moved = Vector3.zero;

            Vector3 goal = follow.position + Quaternion.Euler(0f, follow.eulerAngles.y, 0f) * offset;
            Vector3 correction = Vector3.ClampMagnitude(Flat(goal - transform.position) * catchUp, maxCatchUp);
            Vector3 wanted = Flat(moved) / dt + correction;
            Velocity = Vector3.Lerp(Velocity, wanted, 1f - Mathf.Exp(-8f * dt));

            transform.position = Ground(transform.position + Velocity * dt);

            if (Velocity.magnitude > 1f)
            {
                Quaternion heading = Quaternion.LookRotation(Velocity, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, heading, 1f - Mathf.Exp(-8f * dt));
            }
        }

        /// <summary>The ground above or below a point. With none there, the point at this object's height.</summary>
        public Vector3 Ground(Vector3 point)
        {
            Vector3 from = new(point.x, transform.position.y + 3f, point.z);
            return Physics.Raycast(from, Vector3.down, out RaycastHit hit, 12f, groundLayers, QueryTriggerInteraction.Ignore)
                ? hit.point
                : new Vector3(point.x, transform.position.y, point.z);
        }

        private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
    }
}