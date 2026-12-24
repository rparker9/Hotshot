using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Ropes: each holding tentacle is a rope. Slack, it pulls nothing; stretched past its length, it pulls the knot
    /// toward its hold, up to its strength, and pulls the hold back just as hard. All the creature decides is how
    /// long each rope is:
    ///   - a useful hold (pulling on it moves the knot toward its goal, and up: it carries its own weight) reels in,
    ///     keeping up with how fast it's already closing in, more gently as it gets there;
    ///   - any other pays out slack, so it never drags the knot back;
    ///   - stuck, every rope is a little shorter while the knot sweeps past fast and longer at the ends of its swing:
    ///     how a swing is pumped, so it swings its way out;
    ///   - it hauls the knot onto the surface it holds (the hold plus its radius along the surface), not into it.
    /// Holding what it's after with two or more tentacles, it steadies itself against it, only as hard as its grip allows.
    /// All the ropes together never pull harder than Max Total Pull: many holds spread the load, they don't add up to a slingshot.
    /// Ropes only pull, so nothing in them stops a swing: Swing Braking does, while it has a hold. It brakes motion it doesn't
    /// want (sideways, away from its goal, too fast near it), never motion toward its goal.
    /// </summary>
    public sealed partial class ClaimantMass
    {
        private const float Arriving = 1.5f;             // m from its goal: the least distance it starts reeling in more gently from
        private const float ArrivingMargin = 1.5f;       // starts easing off this many times its stopping distance out
        private const float WeightCarried = 0.8f;        // how much "up" counts toward a hold being useful

        private Vector3[] _tension;   // each rope's pull this step (m/s²), before Max Total Pull shares it out
        private Vector3 _lastGoal;
        private bool _hadGoal;

        private void Pull(float dt)
        {
            Vector3 knot = _rb.position, velocity = _rb.linearVelocity;
            Vector3 toGoal = Steer - knot;   // its goal, or the next bit of the way round to it
            float goalDistance = toGoal.magnitude;
            Vector3 helps = (toGoal / Mathf.Max(goalDistance, 1e-3f) + Vector3.up * WeightCarried).normalized;
            Vector3 goalVelocity = TrackGoal(dt);
            float cap = mostPull * -Physics.gravity.y;   // m/s², all ropes together
            float arriving = Mathf.Min(1f, WayLeft(goalDistance) / ArrivingDistance(velocity - goalVelocity, toGoal, goalDistance, cap));

            float most = strength * -Physics.gravity.y;   // m/s², per tentacle
            float k = most / give, c = 2f * Mathf.Sqrt(k) * ropeDamping;
            float swingPump = Stuck > 0.4f ? pump : 0f;

            Vector3 pull = Vector3.zero;
            if (_tension == null || _tension.Length != _tentacles.Length) _tension = new Vector3[_tentacles.Length];
            for (int i = 0; i < _tentacles.Length; i++)
            {
                _tension[i] = Vector3.zero;
                ClaimantTentacle tentacle = _tentacles[i];
                if (tentacle.Now != ClaimantTentacle.State.Holding || tentacle.Nailed) continue;
                Vector3 hold = tentacle.Hold;
                if (Vector3.Distance(hold, knot) > tentacle.Length * 1.12f)
                {
                    tentacle.LetGo(0.15f);   // torn off
                    Torn?.Invoke(i);
                    continue;
                }

                Vector3 aim = hold + tentacle.HoldNormal * (Radius + 0.05f);
                Vector3 way = aim - knot;
                float distance = Mathf.Max(way.magnitude, 1e-3f);
                way /= distance;
                Vector3 relative = velocity - tentacle.HoldVelocity;
                float closing = Vector3.Dot(relative, way);
                float useful = Vector3.Dot(way, helps);

                float reel = 0f;
                if (useful > 0.2f && closing < TopSpeed)
                {
                    reel = Mathf.Max(0f, closing) * arriving + reelSpeed * Mathf.Min(1f, useful + 0.2f) * arriving;
                    tentacle.Rope = Mathf.Max(0.05f, Mathf.Min(tentacle.Rope, distance) - reel * dt);
                }
                else tentacle.Rope = Mathf.Max(tentacle.Rope, Mathf.Min(tentacle.Length, distance));   // slack

                float sweep = (relative - way * closing).magnitude;
                float rope = tentacle.Rope * (1f - swingPump * Mathf.Min(1f, sweep / 5f));
                float stretch = distance - rope;
                if (stretch <= 0f) continue;

                float tension = Mathf.Clamp(k * stretch + c * (reel - closing), 0f, most);   // damped against the rope's own movement
                pull += way * tension;
                _tension[i] = way * tension;
            }

            // However many ropes pull, together they pull no harder than Max Total Pull; what they hold feels the same share.
            float share = pull.magnitude > cap ? cap / pull.magnitude : 1f;
            for (int i = 0; i < _tentacles.Length; i++)
            {
                if (_tension[i] == Vector3.zero) continue;
                Rigidbody held = _tentacles[i].HoldBody;
                if (held != null && !held.isKinematic)
                    held.AddForceAtPosition(-_tension[i] * (share * _rb.mass), _tentacles[i].Hold, ForceMode.Force);
            }
            pull *= share;

            if (HoldingVehicle >= 2 && _vehicle != null)
            {
                Vector3 steady = (VehicleVelocity(knot) - velocity) * (4f * (1f - arriving * 0.6f));
                pull += Vector3.ClampMagnitude(steady, most * 0.5f);
            }
            else if (Holding > 0) pull += Settle(velocity - goalVelocity, toGoal / Mathf.Max(goalDistance, 1e-3f), arriving, cap);
            _rb.AddForce(pull, ForceMode.Acceleration);
            _effort = pull;
        }

        /// <summary>
        /// Braking through its holds (m/s²): the part of its motion, relative to its goal, that isn't heading for the goal
        /// (a swing, an overshoot), and near the goal the approach too. Toward the goal from further out is left alone.
        /// </summary>
        private Vector3 Settle(Vector3 relative, Vector3 toward, float arriving, float cap)
        {
            float approach = Mathf.Max(0f, Vector3.Dot(relative, toward));
            Vector3 unwanted = relative - toward * (approach * arriving);   // arriving: 1 far out, 0 at the goal
            unwanted.y = Mathf.Min(unwanted.y, 0f) * 0.3f + Mathf.Max(unwanted.y, 0f);   // let it fall; gravity isn't a swing
            return Vector3.ClampMagnitude(-unwanted * settle, cap);
        }

        /// <summary>
        /// How far out from its goal it starts easing off (m): far enough to stop from how fast it's closing in, never
        /// nearer than Arriving. Braking is Swing Braking (slowing in proportion to speed) or Max Total Pull, whichever
        /// is weaker at this speed. As it slows, the zone shrinks with it, so it comes in on a speed it can stop from.
        /// </summary>
        private float ArrivingDistance(Vector3 relative, Vector3 toGoal, float goalDistance, float cap)
        {
            float approach = Vector3.Dot(relative, toGoal / Mathf.Max(goalDistance, 1e-3f));
            if (approach <= 0f) return Arriving;
            float byBraking = settle > 0f ? approach / settle : float.PositiveInfinity;   // proportional braking
            float byStrength = approach * approach / (2f * Mathf.Max(cap, 0.1f));        // braking at full pull
            return Mathf.Max(Arriving, Mathf.Max(byBraking, byStrength) * ArrivingMargin);
        }

        /// <summary>How fast its goal is moving (world), from where it was last step. A jump (new goal, teleport) counts as still.</summary>
        private Vector3 TrackGoal(float dt)
        {
            Vector3 goal = Goal;
            Vector3 goalVelocity = _hadGoal ? (goal - _lastGoal) / dt : Vector3.zero;
            if (goalVelocity.magnitude > 80f) goalVelocity = Vector3.zero;
            _lastGoal = goal;
            _hadGoal = true;
            return goalVelocity;
        }
    }
}
