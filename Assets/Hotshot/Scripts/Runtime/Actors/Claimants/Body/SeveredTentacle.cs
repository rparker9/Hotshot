using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// A tentacle that's been shot off: a copy of its chain, falling where it was, whipping as it goes, then lying on the
    /// road for good (nothing about a claimant ever despawns). Looks only: every machine drops its own copy when the
    /// tentacle's job becomes Severed. Once it has lain still for a moment it stops moving and costs nothing.
    /// </summary>
    public sealed class SeveredTentacle : MonoBehaviour
    {
        private const float StillFor = 1.5f;   // s barely moving before it stops for good

        private Vector3[] _nodes, _previous, _points;
        private float[] _radii;
        private float _segment, _width, _still;
        private int _ground;
        private TubeMesh _tube;

        /// <summary>Drop a copy of this tentacle, moving like this (the knot's velocity), with a jolt where it was cut.</summary>
        public static void Drop(ClaimantTentacle tentacle, Vector3 velocity, Material material, int groundMask)
        {
            var go = new GameObject("Severed tentacle");
            var severed = go.AddComponent<SeveredTentacle>();
            int n = ClaimantTentacle.Nodes;
            severed._nodes = new Vector3[n];
            severed._previous = new Vector3[n];
            severed._points = new Vector3[n];
            severed._radii = new float[n];
            severed._segment = tentacle.Length / (n - 1);
            severed._width = tentacle.Width;
            severed._ground = groundMask;

            const float dt = 1f / 60f;   // about a frame: how far it moved since the last one
            Vector3 jolt = Random.onUnitSphere * 3f + Vector3.up * 2f;
            for (int i = 0; i < n; i++)
            {
                severed._nodes[i] = tentacle.Node(i);
                // Its velocity, as Verlet keeps it: where it was a moment ago. The cut end gets the jolt.
                Vector3 v = velocity + jolt * (1f - i / (n - 1f));
                severed._previous[i] = severed._nodes[i] - v * dt;
            }

            severed._tube = new TubeMesh(n);
            go.AddComponent<MeshFilter>().sharedMesh = severed._tube.Mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
        }

        private void LateUpdate()
        {
            if (_still >= StillFor) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (dt <= 0f) return;

            float moved = 0f;
            for (int i = 0; i < _nodes.Length; i++)
            {
                Vector3 node = _nodes[i], v = (node - _previous[i]) * 0.985f;
                _previous[i] = node;
                _nodes[i] = node + v + Physics.gravity * (dt * dt);
                moved = Mathf.Max(moved, v.magnitude / dt);
            }
            for (int pass = 0; pass < 6; pass++)
                for (int i = 0; i < _nodes.Length - 1; i++)
                {
                    Vector3 delta = _nodes[i + 1] - _nodes[i];
                    float d = delta.magnitude;
                    if (d < 1e-6f) continue;
                    Vector3 fix = delta * ((d - _segment) / d * 0.5f);
                    _nodes[i] += fix;
                    _nodes[i + 1] -= fix;
                }
            for (int i = 0; i < _nodes.Length; i++)
            {
                if (!Physics.Raycast(_nodes[i] + Vector3.up * 0.6f, Vector3.down, out RaycastHit hit, 0.6f + _width,
                                     _ground, QueryTriggerInteraction.Ignore)) continue;
                float floor = hit.point.y + _width * 0.5f;
                if (_nodes[i].y >= floor) continue;
                _nodes[i].y = floor;
                _previous[i] = Vector3.Lerp(_previous[i], _nodes[i], 0.6f);   // friction on the road
            }

            _still = moved < 0.15f ? _still + dt : 0f;
            for (int i = 0; i < _nodes.Length; i++)
            {
                float k = i / (_nodes.Length - 1f);
                _points[i] = transform.InverseTransformPoint(_nodes[i]);
                _radii[i] = _width * (1f - 0.85f * k);
            }
            _tube.Set(_points, _radii);
        }

        private void OnDestroy()
        {
            if (_tube != null) Destroy(_tube.Mesh);
        }
    }
}
