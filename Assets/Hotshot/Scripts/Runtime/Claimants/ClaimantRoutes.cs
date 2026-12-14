using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Where to be for what it wants. The urges say what to get to; this turns that into a goal. Getting there is the
    /// body's business (ClaimantMass finds its own holds round, over and onto anything), so there's no route-finding
    /// here: only a place. Server only, like the mind.
    /// </summary>
    public sealed class ClaimantRoutes
    {
        private const float WorkHeight = 0.4f;   // m above what it climbs to: its knot sits on top, tentacles reach down

        private readonly ClaimantMind _me;

        public ClaimantRoutes(ClaimantMind me) => _me = me;

        private ClaimantMotor Motor => _me.Motor;

        /// <summary>Every frame, whatever it wants. Nothing to keep track of now.</summary>
        public void Tick(float dt) { }

        /// <summary>Out from the truck, this way round it (degrees, 0 = ahead) and this far out from its edge.</summary>
        public void RunRoundTo(float angle, float distance) => Motor.ServerGo(ClaimantGoal.Beside(Spot(angle, distance)));

        /// <summary>On this food, on the ground.</summary>
        public void RunUpTo(Hotshot.World.Organic food)
        {
            Motor.ServerSetFood(food.CenterTransform);
            Motor.ServerGo(ClaimantGoal.Food);
        }

        /// <summary>At its prey, on foot.</summary>
        public void RunUpTo(Vector3 there) => Motor.ServerGo(ClaimantGoal.Prey);

        /// <summary>Onto the truck, at someone on it. Its tentacles do the rest.</summary>
        public void GetAboard(ClaimantTemper.Person after) => ClimbTo(after.Here);

        /// <summary>Along the truck to this point (the truck's space), its knot just above it.</summary>
        public void ClimbTo(Vector3 point) => Motor.ServerGo(ClaimantGoal.Aboard(point + Vector3.up * WorkHeight));

        /// <summary>A spot on an oval this far out from the truck, whatever size the truck is (the truck's space).</summary>
        private Vector3 Spot(float angle, float distance)
        {
            Bounds bounds = Motor.Bounds;
            Vector3 size = bounds.extents + Vector3.one * distance;
            float radians = angle * Mathf.Deg2Rad;
            return new Vector3(bounds.center.x + Mathf.Sin(radians) * size.x, 0f, bounds.center.z + Mathf.Cos(radians) * size.z);
        }
    }
}
