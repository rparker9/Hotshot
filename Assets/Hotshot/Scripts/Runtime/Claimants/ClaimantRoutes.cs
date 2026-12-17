using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Where to be for what it wants. The urges say what to get to; this turns that into a goal. Getting there is the
    /// body's business (ClaimantMass finds its own holds, and its way round the place on a SurfaceGrid), so there's no
    /// route-finding here: only a place, on a real surface where there's a grid. Server only, like the mind.
    ///
    /// Every way of getting somewhere goes through here, so an urge only says what it wants to get to.
    /// </summary>
    public sealed class ClaimantRoutes
    {
        private const float WorkHeight = 0.4f;   // m above what it climbs to: its knot sits on top, tentacles reach down

        private readonly ClaimantMind _me;
        private bool _braced;       // holding its ground: the spot was fixed when it started (Brace)
        private Vector3 _bracedAt;  // world
        private Vector3 _reachFor;  // world: what ReachFor last worked out a spot for
        private Vector3? _reachSpot;

        public ClaimantRoutes(ClaimantMind me) => _me = me;

        private ClaimantMotor Motor => _me.Motor;

        /// <summary>Every frame, whatever it wants. Nothing to keep track of now.</summary>
        public void Tick(float dt) { }

        /// <summary>Out from the truck, this way round it (degrees, 0 = ahead) and this far out from its edge.</summary>
        public void RunRoundTo(float angle, float distance) => Go(ClaimantGoal.Beside(BesideTruck(angle, distance)));

        /// <summary>
        /// Within reach of something (world): on the ground, this share of its tentacle length short of it, on the side
        /// it's coming from, so its tentacles do the last bit; on the truck, climbing to it (no room to stand off).
        /// </summary>
        public void ReachFor(Vector3 at, float share)
        {
            if (Motor.IsOnVehicle(at))
            {
                if (_me.IsThinking) ClimbTo(Motor.Vehicle.InverseTransformPoint(at));
                return;
            }
            // On a surface within reach of it that can see it, if the place has a surface grid (food on top of a wall:
            // the top of the wall beside it). Worked out again when it thinks, or when the thing has moved.
            float reach = _me.Profile.body.tentacleLength * _me.Body.Scale * share;
            if (_me.IsThinking || (at - _reachFor).sqrMagnitude > 0.25f || !_reachSpot.HasValue)
            {
                _reachFor = at;
                Vector3 away = _me.Body.transform.position - at;
                away.y = 0f;
                if (away.sqrMagnitude < 0.01f) away = Vector3.forward;
                Vector3 ideal = at + away.normalized * reach;   // on the side it's coming from, at the thing's height
                _reachSpot = _me.Body.TryStandNear(at, reach, ideal, out Vector3 spot) ? spot : ideal;
            }
            StandAt(_reachSpot.Value);
        }

        /// <summary>Hold its ground where it is now (pulling something in): the spot is fixed until it goes anywhere else.</summary>
        public void Brace()
        {
            if (!_braced) _bracedAt = _me.Body.transform.position;
            Motor.ServerSetSpot(_bracedAt);
            Motor.ServerGo(ClaimantGoal.Spot);
            _braced = true;
        }

        /// <summary>At its prey, on foot.</summary>
        public void RunUpTo(Vector3 there) => Go(ClaimantGoal.Prey);

        /// <summary>Onto the truck, at someone on it. Its tentacles do the rest.</summary>
        public void GetAboard(ClaimantTemper.Person after) => ClimbTo(after.Here);

        /// <summary>Along the truck to this point (the truck's space), its knot just above it.</summary>
        public void ClimbTo(Vector3 point) => Go(ClaimantGoal.Aboard(point + Vector3.up * WorkHeight));

        /// <summary>To this spot on the ground (world).</summary>
        private void StandAt(Vector3 spot)
        {
            Motor.ServerSetSpot(spot);
            Go(ClaimantGoal.Spot);
        }

        /// <summary>Anywhere but where it's braced: it stops bracing.</summary>
        private void Go(ClaimantGoal goal)
        {
            _braced = false;
            if (goal.Kind != GoalKind.Spot) Motor.ServerSetSpot(null);
            Motor.ServerGo(goal);
        }

        /// <summary>A spot on an oval this far out from the truck, whatever size the truck is (the truck's space).</summary>
        private Vector3 BesideTruck(float angle, float distance)
        {
            Bounds bounds = Motor.Bounds;
            Vector3 size = bounds.extents + Vector3.one * distance;
            float radians = angle * Mathf.Deg2Rad;
            return new Vector3(bounds.center.x + Mathf.Sin(radians) * size.x, 0f, bounds.center.z + Mathf.Cos(radians) * size.z);
        }
    }
}
