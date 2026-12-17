using System.Collections.Generic;
using UnityEngine;
using Hotshot.World;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Finding the way round (SERVER, a few times a second). When there's a clear line to its goal it goes straight at
    /// it, as before. When the place's static geometry is in the way, it asks the SurfaceGrid it's in: a flow field from
    /// the goal back to it, then a point a little way along that route (Steer), as far as it can see and reach. Its
    /// holds and ropes head for Steer; how far it still has to go (for easing off) is the whole route (WayLeft).
    ///
    /// No grid where it is, or no surface near it or its goal: straight at it. Sealed off (no way there at all): straight
    /// at it too, so it presses against whatever's in the way until that changes.
    /// </summary>
    public sealed partial class ClaimantMass
    {
        private const float RouteInterval = 0.25f;   // s between looking for the way
        private const int NearSearch = 2;             // cells round a point to look for a node

        private SurfaceFlowField _field;
        private bool _routing;
        private Vector3 _steer;
        private float _wayLeft;       // m along the route, from the knot
        private float _nextRoute;
        private readonly List<Vector3> _route = new();
        private readonly RaycastHit[] _sightHits = new RaycastHit[16];

        /// <summary>Where it's heading now: its goal, or the next bit of the way round to it.</summary>
        public Vector3 Steer => _routing ? _steer : Goal;

        /// <summary>Following a route round something (not straight at its goal).</summary>
        public bool Routing => _routing;

        /// <summary>The route ahead it's looked along (world), for the debug view. Empty when going straight.</summary>
        public IReadOnlyList<Vector3> Route => _route;

        /// <summary>How far it still has to go: the whole route while routing, else the straight distance it's given.</summary>
        private float WayLeft(float straight) => _routing ? Mathf.Max(straight, _wayLeft) : straight;

        private void FindWay()
        {
            if (Time.time < _nextRoute) return;
            _nextRoute = Time.time + RouteInterval;
            _routing = false;
            _route.Clear();
            if (_dead) return;

            Vector3 knot = _rb.position, goal = Goal;
            SurfaceGrid grid = SurfaceGrid.At(knot);
            if (grid == null || Sees(grid.SolidLayers, knot, goal)) return;   // no grid here, or a clear line: straight at it

            float cell = grid.Data.CellSize;
            int from = grid.NearestNode(knot, NearSearch + Mathf.CeilToInt(Radius / cell));
            int to = grid.NearestNode(goal, NearSearch + 1);
            if (from < 0 || to < 0) return;

            if (_field == null || _field.Grid != grid) _field = new SurfaceFlowField(grid);
            if (!_field.Compute(to, from)) return;   // sealed off: straight at it, pressing against what's in the way

            // Along the route as far as it can reach and still see: the first step whatever, then while in sight.
            float reach = Mathf.Max(2f, length * Scale * 0.8f);
            int node = from;
            Vector3 at = grid.NodePosition(from);
            float walked = 0f;
            _steer = at;
            for (int step = 0; step < 64; step++)
            {
                int next = _field.Next(node);
                if (next < 0) break;
                Vector3 p = grid.NodePosition(next);
                walked += Vector3.Distance(at, p);
                if (step > 0 && (walked > reach || !Sees(grid.SolidLayers, knot, p))) break;
                _route.Add(p);
                _steer = p;
                node = next;
                at = p;
            }
            _wayLeft = Vector3.Distance(knot, grid.NodePosition(from)) + _field.DistanceAt(from);
            _routing = true;
        }

        /// <summary>
        /// Nothing of the place (its static geometry) between two points: the solid layers of the grid either is
        /// in, else whatever its tentacles can hold. Food is only hauled along a line like this.
        /// </summary>
        public bool ClearOfPlace(Vector3 from, Vector3 to)
        {
            SurfaceGrid grid = SurfaceGrid.At(from);
            if (grid == null) grid = SurfaceGrid.At(to);
            return Sees(grid != null ? (int)grid.SolidLayers : Mask, from, to);
        }

        /// <summary>
        /// SERVER: where to be to reach something within Reach (m): the surface node nearest Prefer that's within reach of
        /// it and can see it (the top of the wall beside food lying on it, not the air in front). False with no grid there,
        /// or no such node: the caller keeps its own spot.
        /// </summary>
        public bool TryStandNear(Vector3 target, float reach, Vector3 prefer, out Vector3 spot)
        {
            spot = prefer;
            SurfaceGrid grid = SurfaceGrid.At(target);
            if (grid == null) return false;

            SurfaceGridData data = grid.Data;
            Vector3Int centre = grid.CellAt(target);
            int radius = Mathf.CeilToInt(reach / data.CellSize);
            float bestSq = float.MaxValue;
            bool found = false;
            for (int y = -radius; y <= radius; y++)
            for (int z = -radius; z <= radius; z++)
            for (int x = -radius; x <= radius; x++)
            {
                int node = data.NodeAt(centre + new Vector3Int(x, y, z));
                if (node < 0) continue;
                Vector3 p = grid.NodePosition(node);
                if ((p - target).sqrMagnitude > reach * reach) continue;
                float sq = (p - prefer).sqrMagnitude;
                if (sq >= bestSq || !Sees(grid.SolidLayers, p, target)) continue;
                bestSq = sq;
                spot = p;
                found = true;
            }
            return found;
        }

        /// <summary>
        /// Nothing of the place (static, on these layers) between two points. The last bit at the far end doesn't
        /// count: a point on the ground or a wall sits on what it's on.
        /// </summary>
        private bool Sees(int mask, Vector3 from, Vector3 to)
        {
            const float EndSlack = 0.5f;
            Vector3 way = to - from;
            float distance = way.magnitude;
            if (distance <= EndSlack) return true;
            int count = Physics.RaycastNonAlloc(from, way / distance, _sightHits, distance - EndSlack, mask,
                                                QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (_sightHits[i].collider.attachedRigidbody == null) return false;   // the place itself, not something loose
            return true;
        }
    }
}
