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
    /// </summary>
    public sealed partial class ClaimantMass
    {
        private const float StretchAtFullPull = 0.12f;   // m: a rope this far past its length pulls as hard as it can
        private const float Arriving = 1.5f;             // m from its goal: it reels in more gently from here
        private const float WeightCarried = 0.8f;        // how much "up" counts toward a hold being useful

        private void Pull(float dt)
        {
            Vector3 knot = _rb.position, velocity = _rb.linearVelocity;
            Vector3 toGoal = Goal - knot;
            float goalDistance = toGoal.magnitude;
            Vector3 helps = (toGoal / Mathf.Max(goalDistance, 1e-3f) + Vector3.up * WeightCarried).normalized;
            float arriving = Mathf.Min(1f, goalDistance / Arriving);

            float most = strength * -Physics.gravity.y;   // m/s², per tentacle
            float k = most / StretchAtFullPull, c = 2f * Mathf.Sqrt(k) * 0.7f;
            float swingPump = Stuck > 0.4f ? pump : 0f;

            Vector3 pull = Vector3.zero;
            for (int i = 0; i < _tentacles.Length; i++)
            {
                ClaimantTentacle tentacle = _tentacles[i];
                if (tentacle.Now != ClaimantTentacle.State.Holding) continue;
                Vector3 hold = tentacle.Hold;
                if (Vector3.Distance(hold, knot) > tentacle.Length * 1.12f)
                {
                    tentacle.LetGo(0.15f);   // torn off
                    Torn?.Invoke(i);
                    continue;
                }

                Vector3 aim = hold + tentacle.HoldNormal * (radius + 0.05f);
                Vector3 way = aim - knot;
                float distance = Mathf.Max(way.magnitude, 1e-3f);
                way /= distance;
                Vector3 relative = velocity - tentacle.HoldVelocity;
                float closing = Vector3.Dot(relative, way);
                float useful = Vector3.Dot(way, helps);

                float reel = 0f;
                if (useful > 0.2f && closing < topSpeed)
                {
                    reel = Mathf.Max(0f, closing) + reelSpeed * Mathf.Min(1f, useful + 0.2f) * arriving;
                    tentacle.Rope = Mathf.Max(0.05f, Mathf.Min(tentacle.Rope, distance) - reel * dt);
                }
                else tentacle.Rope = Mathf.Max(tentacle.Rope, Mathf.Min(tentacle.Length, distance));   // slack

                float sweep = (relative - way * closing).magnitude;
                float rope = tentacle.Rope * (1f - swingPump * Mathf.Min(1f, sweep / 5f));
                float stretch = distance - rope;
                if (stretch <= 0f) continue;

                float tension = Mathf.Clamp(k * stretch + c * (reel - closing), 0f, most);   // damped against the rope's own movement
                pull += way * tension;
                Rigidbody held = tentacle.HoldBody;
                if (held != null && !held.isKinematic)
                    held.AddForceAtPosition(-way * (tension * _rb.mass), hold, ForceMode.Force);
            }

            if (HoldingVehicle >= 2 && _vehicle != null)
            {
                Vector3 steady = (VehicleVelocity(knot) - velocity) * (4f * (1f - arriving * 0.6f));
                pull += Vector3.ClampMagnitude(steady, most * 0.5f);
            }
            _rb.AddForce(pull, ForceMode.Acceleration);
        }
    }
}
