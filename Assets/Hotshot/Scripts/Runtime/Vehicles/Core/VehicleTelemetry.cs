using UnityEngine;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Snapshot of the vehicle's physical state, refreshed every physics step on the server.
    /// Read it for gameplay checks; subscribe to Vehicle's events for moments (impacts, tipping).
    /// </summary>
    public struct VehicleTelemetry
    {
        public Vector3 Velocity;

        /// <summary>m/s along the vehicle's forward. Negative = reversing.</summary>
        public float ForwardSpeed;

        /// <summary>Degrees between the vehicle's up and world up. 0 = level.</summary>
        public float TiltAngle;

        public int WheelsGrounded;
        public int WheelCount;

        /// <summary>Throttle applied, every wheel on the ground, but barely moving (e.g. mud).</summary>
        public bool IsStuck;
    }

    /// <summary>A collision hard enough to report (see Vehicle.Impacted).</summary>
    public struct VehicleImpact
    {
        /// <summary>The middle of what touched (world).</summary>
        public Vector3 Point;

        /// <summary>Half the size of what touched, on the root's axes (m): a wall is the whole bumper, a pole almost zero.</summary>
        public Vector3 HalfSize;

        /// <summary>The surface's normal, pointing into the body.</summary>
        public Vector3 Normal;

        /// <summary>Relative speed at the moment of impact (m/s).</summary>
        public float Speed;

        /// <summary>Collision impulse (N·s). Scales with mass.</summary>
        public float Impulse;

        /// <summary>How fast the two surfaces were closing, along the contact normal (m/s). A scrape is low.</summary>
        public float ClosingSpeed;

        public Collider Other;

        /// <summary>The other object's Rigidbody, or null for static scenery.</summary>
        public Rigidbody OtherBody;

        /// <summary>The crumple zone takes it: the nose folds instead of denting.</summary>
        public bool Crumpled;
    }

    /// <summary>One physics step of touching the scenery (see Vehicle.Scraped).</summary>
    public struct VehicleScrapeContact
    {
        /// <summary>The middle of what touched (world).</summary>
        public Vector3 Point;

        /// <summary>Half the size of what touched, on the root's axes (m).</summary>
        public Vector3 HalfSize;

        /// <summary>The surface's normal, pointing into the body.</summary>
        public Vector3 Normal;

        /// <summary>How fast the body slides along the surface there (world, m/s).</summary>
        public Vector3 Slide;

        public Collider Other;
    }
}
