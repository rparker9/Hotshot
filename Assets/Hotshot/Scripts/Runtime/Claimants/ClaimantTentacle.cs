using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// One tentacle of a ClaimantMass: what it's holding (or reaching for), and how it looks: a soft chain from its root
    /// on the knot to its tip, drawn as a tapering tube. ClaimantMass decides everything; this only keeps the state
    /// and moves the chain.
    /// </summary>
    public sealed class ClaimantTentacle
    {
        public const int Nodes = 12;

        public enum State { Free, Reaching, Holding }

        // ---- What it is (fixed when built) ----
        public readonly Vector3 Root;     // which way it grows from the knot (world axes; the knot doesn't turn)
        public readonly float BaseLength; // m, at scale 1
        public readonly float BaseWidth;  // m, at the root, at scale 1
        /// <summary>How long it is now (m): its base length, times the claimant's size, times how grown it is.</summary>
        public float Length;
        /// <summary>How thick it is at the root now (m).</summary>
        public float Width;
        public readonly float Phase;      // where its ripple starts
        private readonly Vector3 _bend;   // which way it ripples (with the other way at right angles)

        // ---- What it's doing ----
        public State Now = State.Free;
        public Collider Collider;         // what it holds or is reaching for (null for a world hold)
        public bool World;                // the hold is a fixed world point (the ground, on the others' machines)
        public Vector3 Local;             // the hold, in the collider's space (or the world's)
        public Vector3 LocalNormal;
        public Vector3 From;              // where the tip set off from, relative to the knot
        public float Start, Duration;     // reaching: Time.time it set off, and how long it takes
        public float Cool;                // s before it reaches again
        public bool Nailed;               // a spear holds its tip there: it can't let go (every machine)
        public float Rope;                // holding: how long its rope is now (m, from the knot)

        public ClaimantTentacle(Vector3 root, float length, float width, Transform parent, Material material)
        {
            Root = root.normalized;
            BaseLength = Length = length;
            BaseWidth = Width = width;
            Phase = Random.Range(0f, 7f);
            _bend = Vector3.Cross(Root, Mathf.Abs(Root.y) < 0.9f ? Vector3.up : Vector3.right).normalized;

            var view = new GameObject("Tentacle");
            view.transform.SetParent(parent, false);
            _tube = new TubeMesh(Nodes);
            view.AddComponent<MeshFilter>().sharedMesh = _tube.Mesh;
            view.AddComponent<MeshRenderer>().sharedMaterial = material;
            _view = view.transform;
        }

        /// <summary>The hold (world). Only while reaching or holding.</summary>
        public Vector3 Hold => World ? Local : Collider.transform.TransformPoint(Local);
        public Vector3 HoldNormal => World ? LocalNormal : Collider.transform.TransformDirection(LocalNormal).normalized;
        /// <summary>What it holds moves with this body (a vehicle), or null (the ground, or a world hold).</summary>
        public Rigidbody HoldBody => World || Collider == null ? null : Collider.attachedRigidbody;
        /// <summary>How fast the hold is moving (world): a vehicle's point velocity, or nothing for the ground.</summary>
        public Vector3 HoldVelocity
        {
            get
            {
                Rigidbody body = HoldBody;
                return body != null ? body.GetPointVelocity(Hold) : Vector3.zero;
            }
        }
        /// <summary>Whatever it was holding is still there to hold.</summary>
        public bool HoldIsThere => World || (Collider != null && Collider.enabled && Collider.gameObject.activeInHierarchy);

        /// <summary>Grown back: free, and its chain laid out again from the knot.</summary>
        public void Regrow()
        {
            Nailed = false;
            Now = State.Free;
            Cool = 0f;
            _placed = false;
        }

        public void LetGo(float cool)
        {
            if (Nailed) return;
            Now = State.Free;
            Cool = cool;
        }

        /// <summary>Shown, or not (cut off).</summary>
        public void Show(bool shown)
        {
            if (_view != null && _view.gameObject.activeSelf != shown) _view.gameObject.SetActive(shown);
        }

        private Vector3 _work;
        private bool _working;

        /// <summary>
        /// A work tentacle's tip: it closes in on its target quickly (not in one frame), and as far as it reaches.
        /// </summary>
        public Vector3 WorkToward(Vector3 root, Vector3 target, float dt)
        {
            if (!_working) _work = Tip;
            _working = true;
            _work = Vector3.Lerp(_work, target, 1f - Mathf.Exp(-14f * dt));
            Vector3 out_ = _work - root;
            return root + Vector3.ClampMagnitude(out_, Length);
        }

        /// <summary>
        /// Every machine, looks: a hit. The points near it jump by push (m), less further away (none beyond reach), and
        /// the chain snaps back on its own.
        /// </summary>
        public void Kick(Vector3 point, Vector3 push, float reach)
        {
            if (reach <= 0f) return;
            for (int i = 1; i < Nodes; i++)
            {
                float w = 1f - Vector3.Distance(_nodes[i], point) / reach;
                if (w > 0f) _previous[i] -= push * w;   // Verlet: moving the last position back is a kick forward
            }
        }

        /// <summary>No work this frame: next time it starts from where its tip is.</summary>
        public void StopWork() => _working = false;

        /// <summary>Keep every point of the chain on top of the ground (and anything else in the mask).</summary>
        private void LieOnGround(int groundMask, float thickness)
        {
            for (int i = 1; i < Nodes; i++)
            {
                Vector3 node = _nodes[i];
                if (!Physics.Raycast(node + Vector3.up * 0.6f, Vector3.down, out RaycastHit hit, 0.6f + thickness,
                                     groundMask, QueryTriggerInteraction.Ignore))
                    continue;
                float floor = hit.point.y + thickness * 0.5f;
                if (node.y < floor)
                {
                    _nodes[i].y = floor;
                    _previous[i] = Vector3.Lerp(_previous[i], _nodes[i], 0.5f);   // friction: it stops sliding
                }
            }
        }

        public void Destroy()
        {
            if (_view != null) Object.Destroy(_view.gameObject);
            if (_tube != null) Object.Destroy(_tube.Mesh);
        }

        // ============================================================
        // LOOKS
        // ============================================================

        private readonly Vector3[] _nodes = new Vector3[Nodes], _previous = new Vector3[Nodes];
        private readonly Vector3[] _points = new Vector3[Nodes];
        private readonly float[] _radii = new float[Nodes];
        private readonly TubeMesh _tube;
        private readonly Transform _view;
        private bool _placed;

        /// <summary>The tip, as drawn (world).</summary>
        public Vector3 Tip => _nodes[Nodes - 1];
        /// <summary>A point along it, as drawn (world): 0 is the root, Nodes - 1 the tip.</summary>
        public Vector3 Node(int i) => _nodes[i];
        /// <summary>It has been drawn at least once (it's been seen where it is).</summary>
        public bool Drawn => _placed;

        /// <summary>
        /// Every frame: the chain. Pinned at its root; at its tip too while it holds or reaches. Free, it ripples and
        /// floats out from the knot, trailing as the knot moves. Holding, it draws taut and short, and thickens.
        /// </summary>
        /// <param name="root">Where it grows from (world).</param>
        /// <param name="tip">Where its tip has to be, or null if it's free.</param>
        /// <param name="knotVelocity">How fast the knot is moving (world).</param>
        /// <param name="limp">Dead or stunned: it hangs and lies on the ground (groundMask), no ripple, no floating out.</param>
        public void Draw(Vector3 root, Vector3? tip, Vector3 knotVelocity, float dt, bool limp = false, int groundMask = 0)
        {
            if (!_placed)
            {
                for (int i = 0; i < Nodes; i++) _nodes[i] = _previous[i] = root + Root * (Length * i / (Nodes - 1));
                _placed = true;
            }

            float span = tip.HasValue ? Vector3.Distance(root, tip.Value) : Length;
            bool taut = Now == State.Holding;
            float segment = (taut ? Mathf.Min(Length, span * 1.03f) : Length) / (Nodes - 1);
            float squeeze = taut ? Mathf.Min(1.6f, Mathf.Sqrt(Length / Mathf.Max(0.3f, span))) : 1f;
            float time = Time.time;

            // Soft chain: carried on, a little gravity, and always a ripple running down it (smaller while it holds).
            for (int i = 1; i < Nodes; i++)
            {
                Vector3 node = _nodes[i];
                Vector3 velocity = (node - _previous[i]) * (limp ? 0.96f : 0.9f);
                _previous[i] = node;
                node += velocity + Physics.gravity * (dt * dt * (limp ? 1f : 0.3f));
                if (limp)
                {
                    _nodes[i] = node;
                    continue;
                }

                float k = i / (Nodes - 1f);
                Vector3 along = (node - _nodes[i - 1]).normalized;
                Vector3 a = Vector3.Cross(along, _bend).normalized, b = Vector3.Cross(along, a);
                float amp = (Now == State.Free ? 0.022f : 0.006f) * k;
                float wave = time * 7f - i * 0.9f + Phase;
                _nodes[i] = node + a * (Mathf.Sin(wave) * amp) + b * (Mathf.Cos(wave * 0.8f) * amp * 0.6f);
            }

            if (!tip.HasValue && !limp)
            {
                // Nothing to hold: it floats out from the knot, trailing behind its motion.
                Vector3 rest = root + Root * (0.55f * Length) - knotVelocity * 0.03f;
                _nodes[Nodes - 1] += (rest - _nodes[Nodes - 1]) * 0.12f;
            }

            for (int pass = 0; pass < 8; pass++)
            {
                _nodes[0] = root;
                if (tip.HasValue) _nodes[Nodes - 1] = tip.Value;
                for (int i = 0; i < Nodes - 1; i++)
                {
                    Vector3 delta = _nodes[i + 1] - _nodes[i];
                    float distance = delta.magnitude;
                    if (distance < 1e-6f) continue;
                    Vector3 fix = delta * ((distance - segment) / distance * 0.5f);
                    if (i > 0) _nodes[i] += fix;
                    if (!(tip.HasValue && i + 1 == Nodes - 1)) _nodes[i + 1] -= fix;
                }
            }
            if (limp && groundMask != 0) LieOnGround(groundMask, Width);
            Shape(squeeze);
        }

        /// <summary>Every frame while frozen, instead of Draw: the shape it had, carried along by the knot, pushed up by the ground.</summary>
        public void DrawFrozen(Vector3 root, int groundMask)
        {
            Vector3 moved = root - _nodes[0];
            for (int i = 0; i < Nodes; i++) _nodes[i] += moved;
            LieOnGround(groundMask, Width);
            for (int i = 0; i < Nodes; i++) _previous[i] = _nodes[i];   // no speed of its own when it thaws
            Shape(_squeeze);
        }

        private float _squeeze = 1f;

        private void Shape(float squeeze)
        {
            _squeeze = squeeze;
            for (int i = 0; i < Nodes; i++)
            {
                float k = i / (Nodes - 1f);
                _points[i] = _view.InverseTransformPoint(_nodes[i]);
                _radii[i] = Width * squeeze * (1f - 0.85f * k);
            }
            _tube.Set(_points, _radii);
        }
    }
}
