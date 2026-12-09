using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>
    /// One arm: it starts at this transform, its hand follows a target, and the elbow is worked out
    /// between them. Visual only: every machine moves its own arms.
    /// </summary>

    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class ClaimantArm : MonoBehaviour
    {
        private const float MaxStretch = 1.15f;   // how far past its length it can stretch

        [Tooltip("What the hand reaches for.")]
        [SerializeField] private Transform target;
        [Unit("m")][SerializeField, Min(0.1f)] private float length = 2.6f;
        [Tooltip("How quickly the hand follows its target (per second). Higher = snappier.")]
        [SerializeField, Min(0f)] private float followRate = 14f;
        [Tooltip("Which way the elbow sticks out, in this object's space.")]
        [SerializeField] private Vector3 bend = Vector3.up;

        [Unit("m")][SerializeField, Min(0.01f)] private float rootRadius = 0.14f;
        [Unit("m")][SerializeField, Min(0.01f)] private float handRadius = 0.05f;

        private const int Rings = 13;
        private readonly Vector3[] _points = new Vector3[Rings];
        private readonly float[] _radii = new float[Rings];
        private TubeMesh _tube;

        public Vector3 Root => transform.position;
        public Vector3 Elbow { get; private set; }
        public Vector3 Hand { get; private set; }

        private void OnEnable()
        {
            if (target == null)
                Debug.LogError($"[ClaimantArm] {name}: no Target, so the arm won't move.", this);
            Hand = Root + transform.forward * (length * 0.5f);
        }

        private void OnDestroy()
        {
            if (_tube != null) Destroy(_tube.Mesh);
        }

        private void Awake()
        {
            _tube = new TubeMesh(Rings);
            GetComponent<MeshFilter>().sharedMesh = _tube.Mesh;
            if (GetComponent<MeshRenderer>().sharedMaterial == null)
                Debug.LogError($"[ClaimantArm] {name}: the Mesh Renderer has no material.", this);
        }

        private void LateUpdate()
        {
            if (target == null) return;   // reported in OnEnable

            Hand = Vector3.Lerp(Hand, target.position, 1f - Mathf.Exp(-followRate * Time.deltaTime));
            Solve();
            Draw();
        }

        /// <summary>Keeps the hand within reach, then places the elbow.</summary>
        private void Solve()
        {
            Vector3 toHand = Hand - Root;
            float distance = toHand.magnitude;
            float max = length * MaxStretch;
            if (distance > max)
            {
                toHand *= max / distance;
                distance = max;
                Hand = Root + toHand;
            }

            // Two equal halves. If the arm is stretched, the halves grow just enough to meet.
            float half = Mathf.Max(length, distance * 1.004f) * 0.5f;

            Vector3 side = Vector3.ProjectOnPlane(transform.TransformDirection(bend), toHand);
            if (side.sqrMagnitude < 1e-4f) side = Vector3.ProjectOnPlane(transform.right, toHand);

            float height = Mathf.Sqrt(half * half - distance * distance * 0.25f);
            Elbow = Root + toHand * 0.5f + side.normalized * height;
        }

        /// <summary>A smooth curve from root to hand that passes through the elbow.</summary>
        private void Draw()
        {
            Vector3 control = 2f * Elbow - (Root + Hand) * 0.5f;
            for (int i = 0; i < Rings; i++)
            {
                float t = i / (Rings - 1f), u = 1f - t;
                Vector3 point = Root * (u * u) + control * (2f * u * t) + Hand * (t * t);
                _points[i] = transform.InverseTransformPoint(point);

                float knuckle = 0.028f * Mathf.Exp(-Mathf.Pow((t - 0.5f) / 0.1f, 2f));   // a bump at the elbow
                _radii[i] = Mathf.Lerp(rootRadius, handRadius, t) + knuckle;
            }
            _tube.Set(_points, _radii);
        }

        private void OnDrawGizmos()
        {
            if (!Application.isPlaying) return;
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(Root, Elbow);
            Gizmos.DrawLine(Elbow, Hand);
            Gizmos.DrawWireSphere(Hand, 0.08f);
        }
    }
}