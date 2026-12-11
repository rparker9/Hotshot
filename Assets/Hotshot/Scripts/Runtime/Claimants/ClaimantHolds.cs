using System;
using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// The hands that hold it on: every arm whose job is Hold, whenever it wants to be on the vehicle (or already is):
    /// from the ground as it runs alongside, in the air, on it. Catching hold is how it gets on.
    /// Each hand is free, reaching or holding.
    ///
    ///   Free: it looks for a hold. A few rays out from its side of the body, leaning toward where it wants to be;
    ///     each hit is scored (a comfortable distance, toward the goal, not crowding another hand). The best wins.
    ///   Reaching: the hand travels there in an arc, taking time. It holds nothing until it lands.
    ///   Holding: a spring and damper between the body and that point, in the point's own motion, pulling the
    ///     vehicle back just as hard. It reels the body in, but only as far as the other hands allow. Too much force
    ///     and it's torn off (HandTorn).
    ///
    /// A couple of hands move at once while it has a steady hold; with fewer than two holding, every free hand reaches
    /// at once, faster (panic). Climbing is letting go with the hand furthest behind and reaching again nearer.
    ///
    /// Every machine runs this, so every machine draws hands on its own copy of the vehicle. Only the server's
    /// pull the body (the others play its position back).
    /// For now hands only hold the vehicle it's after; anything else comes with the next steps.
    /// </summary>
    public sealed class ClaimantHolds
    {
        private const float MaxReelStretch = 0.05f;   // m: the most tension reeling in can add
        private const int Samples = 6;                // rays per look for a hold
        private const float Crowded = 0.4f;           // m: hands closer than this crowd each other
        private const int MinHolds = 2;               // climbing never lets go below this

        private enum State { Free, Reaching, Holding }

        private sealed class Hand
        {
            public State State;
            public Collider Collider;
            public Vector3 Local, LocalNormal;   // the hold, in the collider's space
            public Vector3 FromLocal;           // where the hand set off from, in the vehicle's space
            public float Start, Duration, NextTry, Rest, Wobble;

            public Vector3 Point => Collider.transform.TransformPoint(Local);
            public Vector3 Normal => Collider.transform.TransformDirection(LocalNormal).normalized;
        }

        private readonly ClaimantMotor _motor;
        private readonly ClaimantBody _body;
        private readonly RaycastHit[] _hits = new RaycastHit[8];
        private readonly int _mask = ~LayerMask.GetMask("Hitbox", "Ragdoll", "Character", "Ignore Raycast", "UI", "Water");
        private Hand[] _hands = new Hand[0];
        private float _nextAdvance;

        public ClaimantHolds(ClaimantMotor motor, ClaimantBody body)
        {
            _motor = motor;
            _body = body;
        }

        /// <summary>Hands holding right now.</summary>
        public int Count { get; private set; }
        /// <summary>The most loaded hand, as a share of what it can take (0..1).</summary>
        public float WorstLoad { get; private set; }

        public bool IsHolding(int arm) => arm < _hands.Length && _hands[arm].State == State.Holding;
        /// <summary>Holding something, or on its way to.</summary>
        public bool IsBusy(int arm) => arm < _hands.Length && _hands[arm].State != State.Free;

        public void ReleaseAll()
        {
            foreach (Hand hand in _hands) hand.State = State.Free;
            Count = 0;
        }

        // ============================================================
        // PHYSICS (FixedUpdate, every machine)
        // ============================================================

        /// <param name="body">The body's position.</param>
        /// <param name="rb">The body to pull: the server's, null on the others.</param>
        /// <param name="vehicle">The only thing it holds, for now.</param>
        /// <param name="active">Whether its Hold hands should be holding on at all (on it, or leaping at it).</param>
        /// <param name="goal">Where it wants to be (world).</param>
        /// <param name="torn">Called for each hand torn off (server only).</param>
        public void Step(float dt, Vector3 body, Rigidbody rb, Rigidbody vehicle, bool active, Vector3 goal, Action<int> torn)
        {
            if (_hands.Length != _body.ArmCount)
            {
                _hands = new Hand[_body.ArmCount];
                for (int i = 0; i < _hands.Length; i++) _hands[i] = new Hand { Wobble = i * 1.7f };
            }

            ClaimantProfile.Physical tuning = _motor.Profile.physical;
            float now = Time.time;

            // Who's holding: only Hold hands, only while it's on or leaping, only on what's still there.
            Count = 0;
            int moving = 0;
            for (int i = 0; i < _hands.Length; i++)
            {
                Hand hand = _hands[i];
                bool mine = active && _motor.Jobs[i].Kind == JobKind.Hold;
                if (hand.State != State.Free && (!mine || hand.Collider == null || !hand.Collider.enabled ||
                                                  !hand.Collider.gameObject.activeInHierarchy))
                    hand.State = State.Free;
                if (hand.State == State.Reaching && now >= hand.Start + hand.Duration)
                {
                    hand.State = State.Holding;
                    hand.Rest = Vector3.Distance(body, hand.Point);   // holds the body where it is when the hand lands
                }
                if (hand.State == State.Holding) Count++;
                else if (hand.State == State.Reaching) moving++;
            }

            if (rb != null) Pull(dt, body, rb, tuning, torn);
            if (!active) return;
            if (_motor.IsHolding) Advance(now, goal, moving, tuning);
            Reach(now, body, vehicle, goal, ref moving, tuning);
        }

        /// <summary>Server: each holding hand pulls the body (and the vehicle back). Shared, so any number is as stable as one.</summary>
        private void Pull(float dt, Vector3 body, Rigidbody rb, ClaimantProfile.Physical tuning, Action<int> torn)
        {
            float omega = 2f * Mathf.PI * tuning.frequency;
            float k = Mathf.Min(omega * omega, 0.5f / (dt * dt));                  // kept inside what one physics
            float c = Mathf.Min(2f * tuning.dampingRatio * omega, 0.8f / dt);      // step can integrate
            float share = Count > 0 ? 1f / Count : 0f;

            WorstLoad = 0f;
            for (int i = 0; i < _hands.Length; i++)
            {
                Hand hand = _hands[i];
                if (hand.State != State.Holding) continue;
                ClaimantArm arm = _body.Arm(i);
                Vector3 point = hand.Point;
                Vector3 toPoint = point - body;
                float dist = toPoint.magnitude;
                if (dist > arm.Length * 1.15f + Vector3.Distance(arm.Root, body))
                {
                    Tear(i, torn);   // stretched past its length
                    continue;
                }

                // Reel in toward Rest Length, but never more than a few cm past where the body is, and never let out.
                hand.Rest = Mathf.Min(hand.Rest, Mathf.Max(Mathf.MoveTowards(hand.Rest, tuning.restLength, tuning.reelSpeed * dt),
                                                           dist - MaxReelStretch));

                Rigidbody held = hand.Collider.attachedRigidbody;
                Vector3 pointVelocity = held != null ? held.GetPointVelocity(point) : Vector3.zero;
                Vector3 dir = dist > 1e-4f ? toPoint / dist : Vector3.zero;
                Vector3 force = (dir * (k * (dist - hand.Rest)) - (rb.linearVelocity - pointVelocity) * c) * (share * rb.mass);

                float load = tuning.armStrength > 0f ? force.magnitude / tuning.armStrength : 0f;
                WorstLoad = Mathf.Max(WorstLoad, Mathf.Min(load, 1f));
                if (load > 1f)
                {
                    force /= load;   // one last tug at full strength, then it's torn off
                    Tear(i, torn);
                }

                rb.AddForce(force, ForceMode.Force);
                if (held != null && !held.isKinematic) held.AddForceAtPosition(-force, point, ForceMode.Force);
            }
        }

        private void Tear(int arm, Action<int> torn)
        {
            _hands[arm].State = State.Free;
            _hands[arm].NextTry = Time.time + 0.25f;
            Count--;
            torn?.Invoke(arm);
        }

        /// <summary>Climbing: the hand furthest behind (further from the goal than the body is) lets go.</summary>
        private void Advance(float now, Vector3 goal, int moving, ClaimantProfile.Physical tuning)
        {
            if (now < _nextAdvance || Count <= MinHolds || moving >= tuning.maxMoving) return;
            Vector3 body = _motor.transform.position;
            if (Vector3.Distance(body, goal) < 0.5f) return;   // there
            _nextAdvance = now + tuning.regripInterval * UnityEngine.Random.Range(0.8f, 1.25f);

            Hand worst = null;
            float worstDistance = Vector3.Distance(body, goal);
            foreach (Hand hand in _hands)
            {
                if (hand.State != State.Holding) continue;
                float d = Vector3.Distance(hand.Point, goal);
                if (d <= worstDistance) continue;
                worst = hand;
                worstDistance = d;
            }
            if (worst != null) worst.State = State.Free;
        }

        /// <summary>Free hands choose a hold and set off: a couple at a time, or all at once in a panic.</summary>
        private void Reach(float now, Vector3 body, Rigidbody vehicle, Vector3 goal, ref int moving, ClaimantProfile.Physical tuning)
        {
            bool panic = Count < 2;
            Vector3 toGoal = (goal - body).normalized;
            for (int i = 0; i < _hands.Length; i++)
            {
                Hand hand = _hands[i];
                if (hand.State != State.Free || _motor.Jobs[i].Kind != JobKind.Hold || now < hand.NextTry) continue;
                if (!panic && moving >= tuning.maxMoving) break;
                hand.NextTry = now + UnityEngine.Random.Range(0.05f, 0.12f);

                ClaimantArm arm = _body.Arm(i);
                if (!TryChoose(i, arm, body, vehicle, toGoal, tuning, out RaycastHit hold)) continue;

                Transform holdTransform = hold.collider.transform;
                hand.Collider = hold.collider;
                hand.Local = holdTransform.InverseTransformPoint(hold.point);
                hand.LocalNormal = holdTransform.InverseTransformDirection(hold.normal);
                hand.FromLocal = _motor.Vehicle.InverseTransformPoint(arm.Hand);
                float speed = panic ? tuning.panicHandSpeed : tuning.handSpeed;
                hand.Duration = Mathf.Clamp(Vector3.Distance(arm.Hand, hold.point) / speed, 0.07f, 0.6f);
                hand.Start = now;
                hand.State = State.Reaching;
                moving++;
            }
        }

        private bool TryChoose(int index, ClaimantArm arm, Vector3 body, Rigidbody vehicle, Vector3 toGoal,
                               ClaimantProfile.Physical tuning, out RaycastHit best)
        {
            best = default;
            float bestScore = -0.5f;
            Vector3 shoulder = arm.Root;
            Vector3 outward = (shoulder - body).normalized;
            float range = Vector3.Distance(shoulder, body) + arm.Length;

            for (int sample = 0; sample < Samples; sample++)
            {
                Vector3 dir = (outward * 0.7f + toGoal * 0.6f + UnityEngine.Random.onUnitSphere * 0.8f).normalized;
                if (dir == Vector3.zero) continue;
                int count = Physics.RaycastNonAlloc(body, dir, _hits, range, _mask, QueryTriggerInteraction.Ignore);
                for (int h = 0; h < count; h++)
                {
                    RaycastHit hit = _hits[h];
                    if (vehicle == null || hit.collider.attachedRigidbody != vehicle) continue;   // the vehicle only, for now
                    if (Vector3.Dot(hit.normal, -dir) < 0.15f) continue;                          // only grazed it

                    float reach = Vector3.Distance(shoulder, hit.point);
                    if (reach > arm.Length * 1.05f || reach < 0.25f) continue;

                    float score = 1f - Mathf.Abs(reach - arm.Length * tuning.idealReach) / arm.Length
                                + 0.5f * Vector3.Dot((hit.point - body).normalized, toGoal);
                    for (int other = 0; other < _hands.Length; other++)
                        if (other != index && _hands[other].State != State.Free && _hands[other].Collider != null &&
                            Vector3.Distance(_hands[other].Point, hit.point) < Crowded)
                            score -= 1f;

                    if (score <= bestScore) continue;
                    bestScore = score;
                    best = hit;
                }
            }
            return best.collider != null;
        }

        // ============================================================
        // LOOKS (ClaimantBody, every frame)
        // ============================================================

        /// <summary>A Hold hand: on its hold, on its way there in an arc, or flailing for one.</summary>
        public void Pose(int index, ClaimantArm arm, float dt)
        {
            if (index >= _hands.Length) return;
            Hand hand = _hands[index];
            switch (hand.State)
            {
                case State.Holding:
                    arm.Place(hand.Point);
                    return;

                case State.Reaching:
                {
                    float lift = _motor.Profile.physical.lift;
                    float s = Mathf.Clamp01((Time.time - hand.Start) / hand.Duration);
                    Vector3 from = _motor.Vehicle.TransformPoint(hand.FromLocal);
                    Vector3 position = Vector3.Lerp(from, hand.Point, Mathf.SmoothStep(0f, 1f, s));
                    arm.Place(position + (hand.Normal + _motor.Outward) * (0.5f * lift * Mathf.Sin(Mathf.PI * s)));
                    return;
                }

                default:
                    Flail(index, arm, dt);
                    return;
            }
        }

        /// <summary>Nothing in this hand: it flails outward, searching.</summary>
        public void Flail(int index, ClaimantArm arm, float dt)
        {
            if (index >= _hands.Length) return;
            Hand hand = _hands[index];
            hand.Wobble += dt * (8f + index);
            Transform vehicle = _motor.Vehicle;
            Vector3 flail = _motor.Outward * (0.6f + 0.5f * Mathf.Sin(hand.Wobble))
                          + Vector3.up * (0.8f * Mathf.Sin(hand.Wobble * 0.7f + index) - 0.1f)
                          + vehicle.forward * (0.4f * Mathf.Cos(hand.Wobble) - 0.7f * arm.Length);
            arm.ReachFor(arm.Root + flail, 12f);
        }

        /// <summary>Out of control: every hand thrown about.</summary>
        public void Tumble(int index, ClaimantArm arm, Quaternion body, Vector3 shoulder, float dt)
        {
            if (index >= _hands.Length) return;
            Hand hand = _hands[index];
            hand.Wobble += dt * (9f + index);
            Vector3 way = new(Mathf.Sign(shoulder.x), 0.9f * Mathf.Sin(hand.Wobble),
                              shoulder.z * 2f + 0.5f * Mathf.Cos(hand.Wobble * 1.3f));
            Vector3 point = arm.Root + body * way.normalized * (arm.Length * 0.8f);
            point.y = Mathf.Max(point.y, _motor.Ground(point).y + 0.05f);
            arm.ReachFor(point, 13f);
        }
    }
}
