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
        private const float RootRadius = 0.14f;
        private const float HandRadius = 0.05f;
        private const int Rings = 13;
        private const int RingsPerHitbox = 3;      // an arm is curved, so it takes a few straight ones
        private const float HitboxRadius = 0.17f;  // a bit kinder than the arm looks

        private readonly Vector3[] _points = new Vector3[Rings];
        private readonly float[] _radii = new float[Rings];
        private TubeMesh _tube;

        private Vector3 _bend = Vector3.up;   // which way the elbow sticks out, in this object's space
        private Vector3 _goal;
        private float _rate;
        private bool _reaching;
        private ClaimantHitbox[] _hitboxes = new ClaimantHitbox[0];

        public float Length { get; private set; } = 1f;
        public Vector3 Root => transform.position;
        public Vector3 Elbow { get; private set; }
        public Vector3 Hand { get; private set; }

        private void Awake()
        {
            _tube = new TubeMesh(Rings);
            GetComponent<MeshFilter>().sharedMesh = _tube.Mesh;
        }

        private void OnDestroy()
        {
            if (_tube != null) Destroy(_tube.Mesh);
        }

        /// <summary>Called once by the body that owns this arm.</summary>
        public void Setup(float length, Vector3 bend, Material material)
        {
            Length = length;
            _bend = bend;
            GetComponent<MeshRenderer>().sharedMaterial = material;
            Hand = Root + Vector3.down * (length * 0.5f);
        }

        /// <summary>Let bullets hit it.</summary>
        public void AddHitboxes()
        {
            _hitboxes = new ClaimantHitbox[(Rings - 1) / RingsPerHitbox];
            for (int i = 0; i < _hitboxes.Length; i++)
                _hitboxes[i] = new ClaimantHitbox(transform, $"Hitbox {i + 1}", HitboxRadius);
        }

        /// <summary>Put the hand exactly here.</summary>
        public void Place(Vector3 point)
        {
            Hand = point;
            _reaching = false;
        }

        /// <summary>Move the hand toward a point. Rate is per second: 4 creeps, 40 strikes.</summary>
        public void ReachFor(Vector3 point, float rate)
        {
            _goal = point;
            _rate = rate;
            _reaching = true;
        }

        /// <summary>Move the hand along with whatever carries it (the truck, or the body in the air).</summary>
        public void Carry(Vector3 moved) => Hand += moved;

        /// <summary>Turn the elbow toward a new direction, in this object's space.</summary>
        public void BendToward(Vector3 bend, float dt) => _bend = Vector3.Lerp(_bend, bend, 1f - Mathf.Exp(-10f * dt));

        /// <summary>Called by the body every frame, after the body itself has moved.</summary>
        public void Tick(float dt)
        {
            if (_reaching) Hand = Vector3.Lerp(Hand, _goal, 1f - Mathf.Exp(-_rate * dt));
            Solve();
            Draw();
        }

        /// <summary>Keeps the hand within reach, then places the elbow.</summary>
        private void Solve()
        {
            Vector3 toHand = Hand - Root;
            float distance = toHand.magnitude;
            float max = Length * MaxStretch;
            if (distance > max)
            {
                toHand *= max / distance;
                distance = max;
                Hand = Root + toHand;
            }

            // Two equal halves. If the arm is stretched, the halves grow just enough to meet.
            float half = Mathf.Max(Length, distance * 1.004f) * 0.5f;

            Vector3 side = Vector3.ProjectOnPlane(transform.TransformDirection(_bend), toHand);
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
                _radii[i] = Mathf.Lerp(RootRadius, HandRadius, t) + knuckle;
            }
            _tube.Set(_points, _radii);

            for (int i = 0; i < _hitboxes.Length; i++)
                _hitboxes[i].Span(transform.TransformPoint(_points[i * RingsPerHitbox]),
                                  transform.TransformPoint(_points[(i + 1) * RingsPerHitbox]));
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