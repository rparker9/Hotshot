using System.Collections.Generic;
using UnityEngine;
using Hotshot.Claimants;

namespace Hotshot.Spikes
{
    /// <summary>
    /// SPIKE, THROWAWAY (part 2): a real physics body held on only by its hands, now with the old claimant's look
    /// (lumps and tube arms, from its Profile) and deliberate hands. No mind, no networking, host only.
    /// Spawned by ClaimantPhysicsSpikeSpawner (F8 to F12).
    ///
    /// Physics (unchanged from part 1): a dynamic Rigidbody sphere on the Ragdoll layer. A holding hand is a
    /// spring and damper between the body and a point on any collider, in that point's own motion, and pulls back
    /// on what it holds. Too much force on one hand and it slips; more hands share the load.
    ///
    /// Hands (new): each arm is free, reaching, or holding.
    ///   - Free arms look for a hold: a few rays out from their own side of the body, leaning toward the target.
    ///     Each hit is scored: a comfortable distance, toward the target, not crowding another hand, and moving
    ///     with the body (a road rushing past scores badly). The best one wins.
    ///   - Reaching: the hand travels there in an arc off the surface, taking time. It holds nothing until it lands.
    ///   - Only a couple of arms move at once while it has a steady hold. Losing its grip, every free arm
    ///     reaches at once, and faster (panic).
    ///   - Climbing: every so often the hand furthest behind lets go and reaches again, nearer the target.
    /// The body turns its back to the surfaces it holds and its front to the target; the lumps wobble.
    ///
    /// All tuning is public: change it on the spawned object in the Inspector while it plays.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ClaimantPhysicsSpike : MonoBehaviour
    {
        public static readonly List<ClaimantPhysicsSpike> All = new();

        // From ClaimantBody: how much longer or shorter each arm is (times Uneven), and the lumps (x, y, z, radius).
        private static readonly float[] LengthVariation = { 0.3f, -1f, 0.75f, -0.35f, 1f, -0.7f, 0.1f };
        private static readonly Vector4[] Lumps =
        {
            new(0f, 0f, 0.12f, 0.42f), new(0.1f, 0.16f, -0.22f, 0.34f), new(-0.14f, -0.08f, -0.3f, 0.31f),
            new(0.05f, -0.14f, 0.36f, 0.3f), new(-0.06f, 0.2f, 0.2f, 0.27f),
        };

        [Header("Body")]
        [Min(1f)] public float mass = 60f;
        [Tooltip("The physics sphere (the lumps are only looks)")]
        [Min(0.05f)] public float radius = 0.45f;

        [Header("Holding")]
        [Tooltip("Distance from the body's centre that holding hands reel it in to (m)")]
        [Min(0f)] public float restLength = 0.9f;
        [Tooltip("How fast a hand reels the body in after it grabs (m/s). It only reels as hard as the other hands " +
                 "allow (a few cm of tension), so hands pulling against each other don't tear themselves off.")]
        [Min(0f)] public float reelSpeed = 1.5f;
        [Tooltip("How stiff the arms are together, as a frequency (Hz). Shared between the holding arms.")]
        [Min(0.1f)] public float frequency = 4f;
        [Tooltip("1 = no bounce, lower = springier")]
        [Range(0f, 2f)] public float dampingRatio = 0.9f;
        [Tooltip("Most force one arm can take before it slips (N)")]
        [Min(0f)] public float armStrength = 1200f;
        [Tooltip("Share of each arm's pull that goes back into what it holds (1 = real physics)")]
        [Range(0f, 1f)] public float reaction = 1f;

        [Header("Reaching")]
        [Tooltip("Arms moving at once while it has a steady hold (2 or more hands holding)")]
        [Range(1, 6)] public int maxMoving = 2;
        [Tooltip("Hand speed while reaching calmly (m/s)")]
        [Min(0.5f)] public float handSpeed = 6f;
        [Tooltip("Hand speed when it's losing its grip (fewer than 2 hands holding)")]
        [Min(0.5f)] public float panicHandSpeed = 16f;
        [Tooltip("How high the hand arcs off the surface on the way (m)")]
        [Min(0f)] public float lift = 0.35f;
        [Tooltip("Favourite hold distance from the shoulder, as a share of the arm's length")]
        [Range(0.2f, 1f)] public float idealReach = 0.6f;
        [Tooltip("How much holds lean toward the target")]
        [Range(0f, 3f)] public float targetBias = 1f;
        [Tooltip("How much it avoids holds moving differently from it, per m/s (a road rushing past)")]
        [Range(0f, 1f)] public float matchSpeed = 0.25f;

        [Header("Climbing (F12 toggles)")]
        public bool climb;
        [Tooltip("Seconds between letting go with the hand furthest behind")]
        [Min(0.05f)] public float regripInterval = 0.35f;
        [Tooltip("Never lets go below this many holds")]
        [Range(1, 6)] public int minHolds = 3;

        [Header("Look")]
        [Tooltip("How fast the body turns to face the target and the surface")]
        [Min(0f)] public float turnRate = 5f;

        [Header("Targets (set by the spawner)")]
        public Rigidbody vehicle;
        public Transform cargo;

        // ---- Readout ----
        public int ArmCount => _arms.Count;
        public int Holds { get; private set; }
        public int Moving { get; private set; }
        public int Slips { get; private set; }
        public float WorstLoad { get; private set; }   // the most loaded arm, as a share of its strength (0..1+)

        private const float MaxReelStretch = 0.05f;   // m: the most tension reeling in can add

        private enum ArmState { Free, Reaching, Holding }

        private sealed class Arm
        {
            public ClaimantArm View;
            public Vector3 Shoulder;       // in the core's space
            public float Side;
            public float Length;

            public ArmState State;
            public Collider Collider;
            public Vector3 Local;          // the hold, in the collider's space
            public Vector3 LocalNormal;
            public Vector3 FromLocal;      // where the hand set off from, in the core's space
            public float Start, Duration;
            public float NextTry;
            public float Rest;             // holding: the length this arm pulls toward (m, from the body's centre)

            public Vector3 Point => Collider.transform.TransformPoint(Local);
            public Vector3 Normal => Collider.transform.TransformDirection(LocalNormal).normalized;
        }

        private readonly List<Arm> _arms = new();
        private Rigidbody _rb;
        private SphereCollider _collider;
        private int _mask;
        private float _nextAdvance;
        private readonly RaycastHit[] _hits = new RaycastHit[8];

        private Transform _core;                         // the visible body: arms and lumps hang off it
        private Quaternion _coreRotation = Quaternion.identity;
        private float _looseness = 0.5f;
        private Transform[] _lumps = new Transform[0];
        private Vector3[] _lumpOffset, _lumpVelocity;
        private Vector3 _lastCore, _lastCoreVelocity;

        private Transform Target => climb && cargo != null ? cargo : vehicle != null ? vehicle.transform : null;

        // ============================================================
        // SETUP
        // ============================================================

        private void Awake()
        {
            int layer = LayerMask.NameToLayer("Ragdoll");
            if (layer < 0) Debug.LogError("[ClaimantPhysicsSpike] No 'Ragdoll' layer: the body will hit people too.", this);
            else gameObject.layer = layer;

            // Hold anything solid except people, hitboxes, ragdolls and water.
            _mask = ~LayerMask.GetMask("Character", "Hitbox", "Ragdoll", "UI", "Ignore Raycast", "Water");

            _rb = gameObject.AddComponent<Rigidbody>();
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.constraints = RigidbodyConstraints.FreezeRotation;   // the core turns for looks; physics doesn't

            _collider = GetComponent<SphereCollider>();
            if (_collider == null) _collider = gameObject.AddComponent<SphereCollider>();
            transform.localScale = Vector3.one;
            Apply();
        }

        /// <summary>Build the look from the old claimant's Profile (null: defaults, and an error).</summary>
        public void Init(ClaimantProfile profile, Rigidbody truck, Transform cargoTarget)
        {
            vehicle = truck;
            cargo = cargoTarget;

            ClaimantProfile.Build build = profile != null ? profile.build : null;
            if (build == null)
                Debug.LogError("[ClaimantPhysicsSpike] No ClaimantProfile (is the old Claimant in the scene?). Using defaults.", this);
            Material material = build != null ? build.material : null;
            if (material == null)
            {
                Debug.LogError("[ClaimantPhysicsSpike] The Profile has no Material. Using the sphere's.", this);
                material = GetComponent<MeshRenderer>().sharedMaterial;
            }
            int count = build != null ? build.arms : 7;
            float length = build != null ? build.armLength : 2.6f;
            float uneven = build != null ? build.uneven : 0.36f;
            _looseness = build != null ? build.looseness : 0.5f;

            MeshRenderer sphere = GetComponent<MeshRenderer>();
            if (sphere != null) sphere.enabled = false;   // the lumps are the look

            _core = new GameObject("Core").transform;
            _core.SetParent(transform, false);
            _lastCore = _core.position;
            BuildArms(count, length, uneven, material);
            BuildLumps(material);
        }

        private void BuildArms(int count, float length, float uneven, Material material)
        {
            int pairs = Mathf.Max(1, (count + 1) / 2);
            for (int i = 0; i < count; i++)
            {
                // ClaimantBody's layout: pairs down the sides, an odd arm from the top.
                bool middle = count % 2 == 1 && i == count - 1;
                float side = i % 2 == 0 ? -1f : 1f;
                Vector3 shoulder = middle
                    ? new Vector3(0f, 0.3f, -0.1f)
                    : new Vector3(side * 0.3f, 0.06f, pairs > 1 ? 0.38f - 0.76f * (i / 2) / (pairs - 1) : 0f);

                var view = new GameObject($"Arm {i + 1}").AddComponent<ClaimantArm>();
                view.transform.SetParent(_core, false);
                view.transform.localPosition = shoulder;
                float armLength = length * (1f + LengthVariation[i % LengthVariation.Length] * uneven);
                view.Setup(armLength, new Vector3(side * 0.95f, 0.3f, -0.75f), material);

                _arms.Add(new Arm { View = view, Shoulder = shoulder, Side = middle ? -0.4f : side, Length = armLength });
            }
        }

        private void BuildLumps(Material material)
        {
            _lumps = new Transform[Lumps.Length];
            _lumpOffset = new Vector3[Lumps.Length];
            _lumpVelocity = new Vector3[Lumps.Length];
            for (int i = 0; i < Lumps.Length; i++)
            {
                GameObject lump = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                lump.name = $"Lump {i + 1}";
                Collider c = lump.GetComponent<Collider>();
                c.enabled = false;
                Destroy(c);
                lump.GetComponent<MeshRenderer>().sharedMaterial = material;
                lump.transform.SetParent(_core, false);
                lump.transform.localPosition = Lumps[i];
                lump.transform.localScale = Vector3.one * (Lumps[i].w * 2f);
                _lumps[i] = lump.transform;
            }
        }

        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);

        private void Apply()
        {
            _rb.mass = mass;
            _collider.radius = radius;
        }

        private void OnValidate()
        {
            if (Application.isPlaying && _rb != null) Apply();
        }

        // ============================================================
        // PHYSICS
        // ============================================================

        private void FixedUpdate()
        {
            if (_core == null) return;   // Init not called yet
            float now = Time.time;
            float dt = Time.fixedDeltaTime;
            Vector3 body = _rb.position;

            // Hands land, holds vanish.
            Holds = 0;
            Moving = 0;
            foreach (Arm arm in _arms)
            {
                if (arm.State != ArmState.Free &&
                    (arm.Collider == null || !arm.Collider.enabled || !arm.Collider.gameObject.activeInHierarchy))
                    Let(arm, now, slipped: false);
                if (arm.State == ArmState.Reaching && now >= arm.Start + arm.Duration)
                {
                    arm.State = ArmState.Holding;
                    arm.Rest = Vector3.Distance(body, arm.Point);   // holds the body where it is when the hand lands
                }
                if (arm.State == ArmState.Holding) Holds++;
                else if (arm.State == ArmState.Reaching) Moving++;
            }

            // Spring and damper per holding hand, in the hold's own motion. Shared, so any number of hands is as
            // stable as one, and kept inside what one physics step can integrate.
            float omega = 2f * Mathf.PI * frequency;
            float k = Mathf.Min(omega * omega, 0.5f / (dt * dt));
            float c = Mathf.Min(2f * dampingRatio * omega, 0.8f / dt);
            float share = Holds > 0 ? 1f / Holds : 0f;

            WorstLoad = 0f;
            foreach (Arm arm in _arms)
            {
                if (arm.State != ArmState.Holding) continue;
                Vector3 point = arm.Point;
                Vector3 toPoint = point - body;
                float dist = toPoint.magnitude;
                if (dist > arm.Length * 1.15f + arm.Shoulder.magnitude)
                {
                    Let(arm, now, slipped: true);   // stretched past its length: torn off
                    continue;
                }

                Rigidbody held = arm.Collider.attachedRigidbody;
                Vector3 pointVelocity = held != null ? held.GetPointVelocity(point) : Vector3.zero;
                Vector3 relative = _rb.linearVelocity - pointVelocity;
                Vector3 dir = dist > 1e-4f ? toPoint / dist : Vector3.zero;

                // Reel in toward Rest Length, but never more than a few cm past where the body actually is: hands
                // pulling against each other settle instead of tearing themselves off. Never lets out.
                arm.Rest = Mathf.Min(arm.Rest, Mathf.Max(Mathf.MoveTowards(arm.Rest, restLength, reelSpeed * dt),
                                                         dist - MaxReelStretch));

                Vector3 force = (dir * (k * (dist - arm.Rest)) - relative * c) * (share * _rb.mass);
                float load = armStrength > 0f ? force.magnitude / armStrength : 0f;
                WorstLoad = Mathf.Max(WorstLoad, load);
                if (load > 1f)
                {
                    force *= 1f / load;   // one last tug at full strength, then it lets go
                    Let(arm, now, slipped: true);
                }

                _rb.AddForce(force, ForceMode.Force);
                if (held != null && !held.isKinematic && reaction > 0f)
                    held.AddForceAtPosition(-force * reaction, point, ForceMode.Force);
            }

            if (climb) Advance(now);
            Reach(now, body);
        }

        /// <summary>Climbing: the hand furthest behind (further from the target than the body is) lets go.</summary>
        private void Advance(float now)
        {
            Transform target = Target;
            if (target == null || now < _nextAdvance || Holds <= minHolds || Moving >= maxMoving) return;
            _nextAdvance = now + regripInterval * Random.Range(0.8f, 1.25f);

            Vector3 goal = target.position;
            Arm worst = null;
            float worstDist = Vector3.Distance(_rb.position, goal);
            foreach (Arm arm in _arms)
            {
                if (arm.State != ArmState.Holding) continue;
                float d = Vector3.Distance(arm.Point, goal);
                if (d > worstDist) { worst = arm; worstDist = d; }
            }
            if (worst != null) Let(worst, now, slipped: false);
        }

        /// <summary>Free arms choose a hold and set off for it: a couple at a time, or all at once in a panic.</summary>
        private void Reach(float now, Vector3 body)
        {
            bool panic = Holds < 2;
            Transform target = Target;
            Vector3 toTarget = target != null ? (target.position - body).normalized : Vector3.zero;

            foreach (Arm arm in _arms)
            {
                if (arm.State != ArmState.Free || now < arm.NextTry) continue;
                if (!panic && Moving >= maxMoving) break;
                arm.NextTry = now + Random.Range(0.05f, 0.12f);
                if (!TryChoose(arm, body, toTarget, out Collider col, out Vector3 point, out Vector3 normal)) continue;

                arm.Collider = col;
                arm.Local = col.transform.InverseTransformPoint(point);
                arm.LocalNormal = col.transform.InverseTransformDirection(normal);
                arm.FromLocal = _core.InverseTransformPoint(arm.View.Hand);
                float speed = panic ? panicHandSpeed : handSpeed;
                arm.Duration = Mathf.Clamp(Vector3.Distance(arm.View.Hand, point) / speed, 0.07f, 0.6f);
                arm.Start = now;
                arm.State = ArmState.Reaching;
                Moving++;
            }
        }

        /// <summary>A few rays out from this arm's side, leaning toward the target. The best-scored hit wins.</summary>
        private bool TryChoose(Arm arm, Vector3 body, Vector3 toTarget, out Collider bestCollider,
                               out Vector3 bestPoint, out Vector3 bestNormal)
        {
            bestCollider = null;
            bestPoint = bestNormal = Vector3.zero;
            float bestScore = -0.5f;

            Vector3 shoulder = body + _coreRotation * arm.Shoulder;
            Vector3 outward = (_coreRotation * arm.Shoulder).normalized;
            float range = arm.Shoulder.magnitude + arm.Length;
            Vector3 bodyVelocity = _rb.linearVelocity;

            for (int sample = 0; sample < 6; sample++)
            {
                Vector3 dir = (outward * 0.7f + toTarget * (targetBias * 0.6f) + Random.onUnitSphere * 0.8f).normalized;
                if (dir == Vector3.zero) continue;
                int count = Physics.RaycastNonAlloc(body, dir, _hits, range, _mask, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                {
                    RaycastHit hit = _hits[i];
                    if (hit.collider == _collider) continue;
                    if (Vector3.Dot(hit.normal, -dir) < 0.15f) continue;   // only grazed it

                    float reach = Vector3.Distance(shoulder, hit.point);
                    if (reach > arm.Length * 1.05f || reach < 0.25f) continue;

                    float score = 1f - Mathf.Abs(reach - arm.Length * idealReach) / arm.Length;
                    if (toTarget != Vector3.zero)
                        score += targetBias * 0.5f * Vector3.Dot((hit.point - body).normalized, toTarget);

                    Rigidbody held = hit.collider.attachedRigidbody;
                    Vector3 pointVelocity = held != null ? held.GetPointVelocity(hit.point) : Vector3.zero;
                    score -= matchSpeed * (bodyVelocity - pointVelocity).magnitude;

                    foreach (Arm other in _arms)
                        if (other != arm && other.State != ArmState.Free && other.Collider != null &&
                            Vector3.Distance(other.Point, hit.point) < 0.4f)
                            score -= 1f;   // crowding another hand

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestCollider = hit.collider;
                        bestPoint = hit.point;
                        bestNormal = hit.normal;
                    }
                }
            }
            return bestCollider != null;
        }

        private void Let(Arm arm, float now, bool slipped)
        {
            arm.State = ArmState.Free;
            arm.NextTry = now + (slipped ? 0.25f : 0f);
            if (slipped) Slips++;
        }

        // ============================================================
        // LOOKS
        // ============================================================

        private void LateUpdate()
        {
            if (_core == null) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (dt <= 0f) return;

            OrientCore(dt);
            PoseLumps(dt);

            float now = Time.time;
            Vector3 up = _core.up;
            for (int i = 0; i < _arms.Count; i++)
            {
                Arm arm = _arms[i];
                ClaimantArm view = arm.View;
                view.BendToward(new Vector3(arm.Side * 0.9f, 0.75f, arm.Shoulder.z * 0.8f), dt);   // away from the surface

                switch (arm.State)
                {
                    case ArmState.Holding:
                        view.Place(arm.Point);
                        break;

                    case ArmState.Reaching:
                    {
                        float s = Mathf.Clamp01((now - arm.Start) / arm.Duration);
                        float e = Mathf.SmoothStep(0f, 1f, s);
                        Vector3 from = _core.TransformPoint(arm.FromLocal);
                        Vector3 to = arm.Point;
                        float arc = Mathf.Sin(Mathf.PI * s) * lift;
                        view.Place(Vector3.Lerp(from, to, e) + (arm.Normal + up) * (0.5f * arc));
                        break;
                    }

                    default:
                    {
                        // Nothing held: flail outward, searching. Otherwise hang, ready.
                        Vector3 outward = _core.TransformDirection(arm.Shoulder.normalized);
                        Vector3 aim = Holds == 0
                            ? outward * 0.75f + _core.right * (0.3f * Mathf.Sin(now * 9f + i * 1.7f))
                                              + up * (0.3f * Mathf.Cos(now * 7f + i))
                            : outward * 0.45f - up * 0.25f;
                        view.ReachFor(view.Root + aim * arm.Length, Holds == 0 ? 12f : 5f);
                        break;
                    }
                }
                view.Tick(dt);
            }

            if (transform.position.y < -500f) Destroy(gameObject);   // fell out of the world
        }

        /// <summary>Back to the surfaces it holds, front to the target. In the air, slowly upright.</summary>
        private void OrientCore(float dt)
        {
            Vector3 up = Vector3.zero;
            foreach (Arm arm in _arms)
                if (arm.State == ArmState.Holding) up += arm.Normal;
            up = up.sqrMagnitude > 1e-4f ? up.normalized : Vector3.Lerp(_core.up, Vector3.up, 0.5f).normalized;

            Transform target = Target;
            Vector3 forward = target != null ? target.position - _core.position : _core.forward;
            forward = Vector3.ProjectOnPlane(forward, up);
            if (forward.sqrMagnitude < 1e-4f) forward = Vector3.ProjectOnPlane(_core.forward, up);
            if (forward.sqrMagnitude < 1e-4f) return;

            Quaternion wanted = Quaternion.LookRotation(forward, up);
            float rate = Holds == 0 ? turnRate * 0.3f : turnRate;
            _core.rotation = Quaternion.Slerp(_core.rotation, wanted, 1f - Mathf.Exp(-rate * dt));
            _coreRotation = _core.rotation;
        }

        /// <summary>ClaimantBody's lumps: each on its own spring, so the body squashes and trails.</summary>
        private void PoseLumps(float dt)
        {
            Vector3 velocity = (_core.position - _lastCore) / dt;
            Vector3 push = Vector3.ClampMagnitude((velocity - _lastCoreVelocity) / dt, 60f);
            push = _core.InverseTransformDirection(push);
            _lastCore = _core.position;
            _lastCoreVelocity = velocity;

            float stiffness = Mathf.Lerp(240f, 50f, _looseness);
            float damping = Mathf.Lerp(14f, 7f, _looseness);
            for (int i = 0; i < _lumps.Length; i++)
            {
                Vector3 pull = -_lumpOffset[i] * stiffness - _lumpVelocity[i] * damping
                             - push * ((0.5f + Lumps[i].w) * _looseness);
                _lumpVelocity[i] += pull * dt;
                _lumpOffset[i] = Vector3.ClampMagnitude(_lumpOffset[i] + _lumpVelocity[i] * dt, 0.3f);
                _lumps[i].localPosition = (Vector3)Lumps[i] + _lumpOffset[i];
            }
        }
    }
}
