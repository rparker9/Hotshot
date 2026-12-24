using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Holds: which to take, and when to let go. Every physics step.
    ///
    /// Taking hold: a free tentacle casts a few rays out from its side of the knot, and a few down onto the ground ahead
    /// of where the knot will be. Each hit is scored: a comfortable distance, toward its goal, ahead of its motion, on
    /// what it's after, anchored (not a loose body light enough to just come to it), not crowding another tentacle,
    /// not just pulling it into a face, and higher up while it's stuck.
    /// It needs a clear line: a tentacle reaches over an edge or round a corner, not through a wall. The tentacle cocks
    /// back, strikes in an arc and latches on. A few reach at once; with fewer than two holding, all of them, faster.
    ///
    /// Letting go: a hold that's behind it, one it has reached, or (flying up toward its goal) anything not pulling its
    /// way. Once it holds what it's after, it lets go of the road. Climbing: the hold furthest behind lets go so it can
    /// reach again nearer. Within Arriving of its goal it stops shuffling its holds about.
    /// Stuck (not moving relative to what it's after): the least useful hold lets go too.
    /// </summary>
    public sealed partial class ClaimantMass
    {
        private const int Samples = 10;
        private const float Crowded = 0.35f;        // m: holds closer than this crowd each other
        private const float RegripInterval = 0.3f;  // s between climbing re-grips
        private const float StillSpeed = 0.4f;      // m/s relative to what it's after: still
        private const float AnchoredMass = 3f;      // × its own mass: a body this heavy counts as anchored
        private const float LooseHold = 2f;         // score lost for a hold on something light enough to just come to it

        private readonly RaycastHit[] _hits = new RaycastHit[8];
        private int _mask;
        private float _regrip;

        private void Think(float dt)
        {
            _ = Mask;   // worked out once, before anything casts with it
            // It heads for Steer (its goal, or the next bit of the way round to it); how far it has to go is all the way.
            Vector3 knot = _rb.position, velocity = _rb.linearVelocity, goal = Steer;
            Vector3 toGoal = goal - knot;
            float steerDistance = toGoal.magnitude;
            float goalDistance = WayLeft(steerDistance);
            Vector3 goalWay = toGoal / Mathf.Max(steerDistance, 1e-3f);
            Vector3 helps = (goalWay + Vector3.up * WeightCarried).normalized;
            float now = Time.time;

            Arrived = goalDistance <= Arriving;
            Grounded = Physics.Raycast(knot, Vector3.down, Radius + 0.3f, GroundMask, QueryTriggerInteraction.Ignore);
            if (_dead) return;
            if (IsStunned || IsDragged)
            {
                HangLimp();
                return;
            }

            // Tentacles land; count what's holding. Tentacles given other work (or slipped) let go of what they held.
            Holding = HoldingVehicle = Moving = 0;
            for (int i = 0; i < _tentacles.Length; i++)
            {
                ClaimantTentacle tentacle = _tentacles[i];
                if (tentacle.Nailed)   // not a hold it chose (ClaimantMass.Speared.cs)
                {
                    _touching[i] = false;
                    continue;
                }
                JobKind job = JobOf(i);
                if (tentacle.Now != ClaimantTentacle.State.Free && (!tentacle.HoldIsThere || job != JobKind.Hold)) tentacle.LetGo(0f);
                _touching[i] = job == JobKind.Hold ? tentacle.Now == ClaimantTentacle.State.Holding : Reaches(i, knot);
                if (tentacle.Now == ClaimantTentacle.State.Reaching && now >= tentacle.Start + tentacle.Duration)
                {
                    bool reaches = Vector3.Distance(RootOf(tentacle, knot), tentacle.Hold) < tentacle.Length * 1.05f;
                    tentacle.Now = reaches ? ClaimantTentacle.State.Holding : ClaimantTentacle.State.Free;
                    tentacle.Rope = Vector3.Distance(knot, tentacle.Hold);
                }
                if (job == JobKind.Hold) _touching[i] = tentacle.Now == ClaimantTentacle.State.Holding;
                if (tentacle.Now == ClaimantTentacle.State.Holding)
                {
                    Holding++;
                    if (_vehicle != null && tentacle.HoldBody == _vehicle) HoldingVehicle++;
                }
                else if (tentacle.Now == ClaimantTentacle.State.Reaching) Moving++;
            }

            // Stuck: not moving relative to what it's after, and not there.
            RelativeSpeed = (velocity - VehicleVelocity(knot)).magnitude;
            Stuck = RelativeSpeed < StillSpeed && goalDistance > 0.6f ? Stuck + dt : 0f;

            LetGoOfWhatsNoUse(knot, velocity, goalWay, helps, goalDistance);
            Climb(knot, goal, goalWay, goalDistance, dt);
            Reach(knot, velocity, goalWay, goalDistance, now);
        }

        /// <summary>Stunned, or dragged off by a spear: nothing holds, reaches or works, and it isn't stuck, it's out.</summary>
        private void HangLimp()
        {
            Holding = HoldingVehicle = Moving = 0;
            Stuck = 0f;
            _hadGoal = false;   // its goal has moved on by the time it wakes: not a burst of speed (TrackGoal)
            for (int i = 0; i < _tentacles.Length; i++)
            {
                _touching[i] = false;
                if (_tentacles[i].Now != ClaimantTentacle.State.Free) _tentacles[i].LetGo(0f);
            }
        }

        private void LetGoOfWhatsNoUse(Vector3 knot, Vector3 velocity, Vector3 goalWay, Vector3 helps, float goalDistance)
        {
            foreach (ClaimantTentacle tentacle in _tentacles)
            {
                if (tentacle.Now != ClaimantTentacle.State.Holding || tentacle.Nailed) continue;

                // It has what it's after: the road can go.
                if (HoldingVehicle > 0 && tentacle.HoldBody != _vehicle)
                {
                    Release(tentacle);
                    continue;
                }
                if (goalDistance <= Arriving) continue;   // there: it stops shuffling about

                Vector3 toHold = tentacle.Hold - knot;
                float distance = toHold.magnitude;
                float useful = Vector3.Dot(toHold / Mathf.Max(distance, 1e-3f), helps);
                Vector3 relative = velocity - tentacle.HoldVelocity;
                bool flying = Vector3.Dot(relative, goalWay) > 2f && relative.y > 0.5f;

                if ((useful < -0.2f && Holding > 1) || (distance < 0.45f && Holding > 2) || (flying && useful < 0.2f))
                    Release(tentacle);
            }
        }

        /// <summary>The hold furthest behind lets go, so it can reach again nearer. Stuck: the least useful one.</summary>
        private void Climb(Vector3 knot, Vector3 goal, Vector3 goalWay, float goalDistance, float dt)
        {
            _regrip -= dt;
            if (_regrip > 0f || HoldingVehicle <= 2 || Moving >= maxMoving || goalDistance <= 1.2f) return;
            _regrip = RegripInterval;

            ClaimantTentacle worst = null;
            float furthest = goalDistance;
            foreach (ClaimantTentacle tentacle in _tentacles)
            {
                if (tentacle.Now != ClaimantTentacle.State.Holding || tentacle.Nailed) continue;
                float d = Vector3.Distance(tentacle.Hold, goal);
                if (d <= furthest) continue;
                furthest = d;
                worst = tentacle;
            }
            if (worst == null && Stuck > 0.5f)
            {
                float least = float.MaxValue;
                foreach (ClaimantTentacle tentacle in _tentacles)
                {
                    if (tentacle.Now != ClaimantTentacle.State.Holding || tentacle.Nailed) continue;
                    float progress = Vector3.Dot(tentacle.Hold - knot, goalWay);
                    if (progress >= least) continue;
                    least = progress;
                    worst = tentacle;
                }
            }
            if (worst != null) worst.LetGo(0f);
        }

        private void Release(ClaimantTentacle tentacle)
        {
            tentacle.LetGo(0.02f);
            Holding--;
        }

        // ============================================================
        // TAKING HOLD
        // ============================================================

        /// <summary>A work tentacle can reach what its job needs (it's touching it), with nothing of the place in the way.</summary>
        private bool Reaches(int i, Vector3 knot)
        {
            Vector3 root = RootOf(_tentacles[i], knot);
            return _motor != null && _motor.WorkTarget(i, root, out Vector3 point)
                   && Vector3.Distance(root, point) <= _tentacles[i].Length * 1.02f
                   && ClearOfPlace(root, point);
        }

        /// <summary>The ground, for standing on: the mind's ground layers, or everything but itself and people.</summary>
        private int GroundMask => _motor != null ? (int)_motor.GroundLayers : Mask;

        /// <summary>What tentacles can hold and lie on: everything solid but itself, people, hitboxes and water.</summary>
        private int Mask => _mask != 0 ? _mask : (_mask = ~LayerMask.GetMask("Ragdoll", "Hitbox", "Character", "UI", "Ignore Raycast", "Water"));

        private void Reach(Vector3 knot, Vector3 velocity, Vector3 goalWay, float goalDistance, float now)
        {
            bool panic = Holding < 2;
            for (int i = 0; i < _tentacles.Length; i++)
            {
                ClaimantTentacle tentacle = _tentacles[i];
                if (tentacle.Now != ClaimantTentacle.State.Free || JobOf(i) != JobKind.Hold) continue;
                tentacle.Cool -= Time.fixedDeltaTime;
                if (tentacle.Cool > 0f) continue;
                if (!panic && Moving >= maxMoving) break;

                if (!TryChoose(tentacle, knot, velocity, goalWay, goalDistance, out RaycastHit hold))
                {
                    tentacle.Cool = 0.05f;
                    continue;
                }

                Vector3 tip = tentacle.Tip;
                Rigidbody body = hold.collider.attachedRigidbody;
                Vector3 holdVelocity = body != null ? body.GetPointVelocity(hold.point) : Vector3.zero;
                float speed = (panic ? strikeSpeed * 1.6f : strikeSpeed) + (velocity - holdVelocity).magnitude;

                Transform on = hold.collider.transform;
                tentacle.Collider = hold.collider;
                tentacle.World = false;
                tentacle.Local = on.InverseTransformPoint(hold.point);
                tentacle.LocalNormal = on.InverseTransformDirection(hold.normal);
                tentacle.From = tip - transform.position;
                tentacle.Start = now;
                tentacle.Duration = Mathf.Clamp(Vector3.Distance(tip, hold.point) / speed, 0.05f, 0.45f);
                tentacle.Now = ClaimantTentacle.State.Reaching;
                Moving++;
            }
        }

        private bool TryChoose(ClaimantTentacle tentacle, Vector3 knot, Vector3 velocity, Vector3 goalWay,
                               float goalDistance, out RaycastHit best)
        {
            best = default;
            float bestScore = -1f;
            Vector3 root = RootOf(tentacle, knot);
            Vector3 relative = velocity - VehicleVelocity(knot);
            Vector3 heading = relative.sqrMagnitude > 1f ? relative.normalized : goalWay;
            Vector3 ahead = Flat(velocity).sqrMagnitude > 1f ? Flat(velocity).normalized : Flat(goalWay).normalized;

            for (int sample = 0; sample < Samples; sample++)
            {
                RaycastHit hit;
                if (sample % 2 == 0)
                {
                    // Out from its side of the knot, leaning toward its goal.
                    Vector3 way = (tentacle.Root * 0.5f + goalWay * 0.6f + Random.onUnitSphere * 0.9f).normalized;
                    if (!Physics.Raycast(knot, way, out hit, Radius + tentacle.Length, _mask, QueryTriggerInteraction.Ignore))
                        continue;
                    if (Vector3.Dot(hit.normal, -way) < 0.15f) continue;   // only grazed it
                }
                else
                {
                    // Down onto the ground ahead of where the knot will be when the tip lands.
                    Vector2 spread = Random.insideUnitCircle * (tentacle.Length * 0.5f);
                    Vector3 from = knot + Flat(velocity) * 0.12f + ahead * (tentacle.Length * Random.Range(0.1f, 0.9f))
                                 + new Vector3(spread.x, 1.5f, spread.y);
                    if (!Physics.Raycast(from, Vector3.down, out hit, 3.5f, _mask, QueryTriggerInteraction.Ignore)) continue;
                }
                if (hit.collider == _shape) continue;

                Vector3 point = hit.point;
                float reach = Vector3.Distance(root + velocity * 0.08f, point);
                if (reach > tentacle.Length * 0.98f || reach < 0.3f || !Clear(knot, point, hit.normal)) continue;

                Vector3 way2 = (point - knot).normalized;
                float score = 1f - Mathf.Abs(reach - 0.65f * tentacle.Length) / tentacle.Length
                            + 0.8f * Vector3.Dot(way2, goalWay)
                            + 0.6f * Vector3.Dot(way2, heading);
                Rigidbody on = hit.collider.attachedRigidbody;

                // How anchored the hold is: a loose body that's light next to it moves instead of it, so it's a poor hold.
                // Static and kinematic things are fully anchored; a truck many times its mass nearly so.
                if (on != null && !on.isKinematic)
                    score -= LooseHold * Mathf.Clamp01(1f - on.mass / (_rb.mass * AnchoredMass));

                if (_vehicle != null && on == _vehicle && goalDistance < 10f) score += 0.5f;
                if (-Vector3.Dot(way2, hit.normal) > 0.75f) score -= 0.6f;   // it would only drag the knot into the face
                if (Stuck > 0.5f) score += 0.8f * (point.y - knot.y);         // stuck: higher, to get up and over
                foreach (ClaimantTentacle other in _tentacles)
                    if (other != tentacle && other.Now != ClaimantTentacle.State.Free && other.HoldIsThere &&
                        Vector3.Distance(other.Hold, point) < Crowded)
                        score -= 1f;

                if (score <= bestScore) continue;
                bestScore = score;
                best = hit;
            }
            return best.collider != null;
        }

        /// <summary>
        /// A clear line from the knot to a hold, apart from its ends: a tentacle reaches over an edge or round a corner,
        /// not through a wall.
        /// </summary>
        private bool Clear(Vector3 knot, Vector3 point, Vector3 normal)
        {
            Vector3 end = point + normal * 0.05f, way = end - knot;
            float distance = way.magnitude;
            if (distance < 1e-3f) return true;
            int count = Physics.RaycastNonAlloc(knot, way / distance, _hits, distance, _mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                if (_hits[i].collider == _shape) continue;
                float at = _hits[i].distance / distance;
                if (at > 0.2f && at < 0.8f) return false;
            }
            return true;
        }
    }
}
