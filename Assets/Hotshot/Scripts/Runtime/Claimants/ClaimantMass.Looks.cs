using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Looks: the knot is a few lumps, each on its own spring so it squashes and trails, drawn as one fleshy surface
    /// that swells into every tentacle (ClaimantBlob); each tentacle is a soft chain
    /// (ClaimantTentacle). A reaching tentacle cocks back toward the knot, then strikes at its hold in an arc off the
    /// surface. Drawn from the interpolated knot every frame.
    /// </summary>
    public sealed partial class ClaimantMass
    {
        // Where each lump sits on the knot, and how big (x, y, z, radius), as a share of the knot's radius.
        private static readonly Vector4[] Lumps =
        {
            new(0f, 0f, 0f, 0.95f), new(0.5f, 0.38f, 0.1f, 0.62f), new(-0.53f, 0.22f, -0.2f, 0.65f),
            new(0.34f, -0.44f, -0.3f, 0.56f), new(-0.28f, -0.5f, 0.35f, 0.56f), new(0.05f, 0.65f, -0.35f, 0.5f),
        };

        private Transform _looks;
        private ClaimantBlob _blob;
        private Vector3[] _lumpCenter;   // each lump's centre now, in the Looks space (the knot's centre, world axes)
        private float[] _lumpRadius;
        private Vector3[] _bulgeDirection;
        private float[] _bulgeAmount, _bulgeCos;

        // The body surface (ClaimantBlob), as shares of the knot's radius.
        private const float BlobSmoothing = 0.12f;   // how soft the creases between lumps are
        private const float BulgeBase = 0.8f;        // where the tentacle bulges start (inside the lumps)
        private const float BulgeLength = 0.5f;      // how far a fully grown tentacle's bulge stands out past that
        private const float BulgeWidth = 1.8f;       // a bulge's half-width at the surface, in tentacle widths
        private Vector3[] _lumpOffset, _lumpVelocity;
        private Vector3 _lastKnot, _lastKnotVelocity;

        // ---- Mood on the body (every machine) ----
        private Material _bodyMaterial;
        private float _excite, _anger, _pale, _life = 1f, _pulsePhase;
        private static readonly int ExciteId = Shader.PropertyToID("_Excite");
        private static readonly int AngerId = Shader.PropertyToID("_Anger");
        private static readonly int PaleId = Shader.PropertyToID("_Pale");
        private static readonly int LifeId = Shader.PropertyToID("_Life");
        private static readonly int PulsePhaseId = Shader.PropertyToID("_PulsePhase");
        private static readonly int PulseSpeedId = Shader.PropertyToID("_PulseSpeed");
        private static readonly int ExcitePulseId = Shader.PropertyToID("_ExcitePulse");
        private const float MoodBlendRate = 3f;    // how fast the looks follow the mood (1/s)
        private const float DeathFadeTime = 4f;    // seconds for the glow to drain out when it dies

        /// <summary>
        /// Every machine: the synced mood onto its material. Feeding and eating make the veins flare and pulse fast,
        /// fighting turns them hot, fear and fleeing pale and flicker them, death drains the glow and stops the breathing.
        /// </summary>
        private void ApplyMood(float dt)
        {
            if (_bodyMaterial == null || _motor == null) return;
            ClaimantMood mood = _motor.Mood;
            bool dead = _dead || _motor.Situation == ClaimantSituation.Dead;

            float excite = mood.Kind switch
            {
                ClaimantMoodKind.Eating => 1f,
                ClaimantMoodKind.Feeding => 0.6f,
                ClaimantMoodKind.Fighting => 0.7f,
                ClaimantMoodKind.Fleeing => 0.3f,
                ClaimantMoodKind.Stalking => 0.1f + 0.35f * mood.Hunger,
                _ => 0f,
            };
            float anger = mood.Kind == ClaimantMoodKind.Fighting ? 1f : 0f;
            float pale = mood.Kind == ClaimantMoodKind.Fleeing ? 1f : 0.6f * mood.Fear;
            if (dead) excite = anger = pale = 0f;

            float blend = 1f - Mathf.Exp(-MoodBlendRate * dt);
            _excite = Mathf.Lerp(_excite, excite, blend);
            _anger = Mathf.Lerp(_anger, anger, blend);
            _pale = Mathf.Lerp(_pale, pale, blend);
            // Frozen: still, and dull under the ice. Quickly, since the shader's wobble would push it through the frost.
            bool frozen = IsFrozen;
            _life = Mathf.MoveTowards(_life, dead || frozen ? 0f : 1f, dt / (frozen || (!dead && _life < 1f) ? 0.2f : DeathFadeTime));

            // The extra pulse from excitement is counted here, so speeding up never jumps the pulse's phase.
            float extra = _bodyMaterial.GetFloat(PulseSpeedId) * (_bodyMaterial.GetFloat(ExcitePulseId) - 1f) * _excite;
            _pulsePhase = Mathf.Repeat(_pulsePhase + extra * dt, 2f * Mathf.PI * 1000f);

            _bodyMaterial.SetFloat(ExciteId, _excite);
            _bodyMaterial.SetFloat(AngerId, _anger);
            _bodyMaterial.SetFloat(PaleId, _pale);
            _bodyMaterial.SetFloat(LifeId, _life);
            _bodyMaterial.SetFloat(PulsePhaseId, _pulsePhase);
        }

        private void BuildLooks()
        {
            // Its own copy of the body material, so its mood shows on it alone (ApplyMood). Still SRP Batcher friendly:
            // that batches by shader, not by material. Destroyed with the claimant.
            if (material != null) _bodyMaterial = new Material(material) { name = $"{material.name} ({name})" };

            _looks = new GameObject("Looks").transform;
            _looks.SetParent(transform, false);

            _lumpOffset = new Vector3[Lumps.Length];
            _lumpVelocity = new Vector3[Lumps.Length];
            _lumpCenter = new Vector3[Lumps.Length];
            _lumpRadius = new float[Lumps.Length];
            _bulgeDirection = new Vector3[count];
            _bulgeAmount = new float[count];
            _bulgeCos = new float[count];
            _blob = new ClaimantBlob(_looks, _bodyMaterial);
            _lastKnot = transform.position;
        }

        private void LateUpdate()
        {
            if (!_built) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (dt <= 0f) return;
            Resize(dt);
            ApplyMood(dt);

            Vector3 knot = transform.position;   // interpolated
            Vector3 velocity = (knot - _lastKnot) / dt;
            Vector3 push = Vector3.ClampMagnitude((velocity - _lastKnotVelocity) / dt, 60f);
            _lastKnot = knot;
            _lastKnotVelocity = velocity;

            // Dead bodies roll along the way they were going, and can be picked up; live ones can't (the Pickup only lists itself while enabled).
            bool dead = _dead || (_motor != null && _motor.Situation == ClaimantSituation.Dead);

            bool frozen = IsFrozen;          // everything stays exactly as it was, whatever else it is
            bool limp = dead || IsStunned;   // its tentacles hang; only a dead one rolls and can be picked up

            // The Pickup is enabled only when the body is dead, so the player can pick it up.
            if (_pickup != null && _pickup.enabled != dead) 
                _pickup.enabled = dead;

            // The knot rolls along the way it was going, as far as it travelled: it stops rolling when it stops sliding.
            if (dead && !frozen && (_pickup == null || !_pickup.IsHeld))
            {
                // Rolls along the way it's going, as far as it travelled: it stops rolling when it stops sliding.
                Vector3 flat = Flat(velocity);
                float speed = flat.magnitude;
                if (speed > 0.01f)
                    _roll = Quaternion.AngleAxis(speed / Radius * Mathf.Rad2Deg * dt, Vector3.Cross(Vector3.up, flat / speed)) * _roll;
            }

            // Each lump on its own spring.
            float stiffness = Mathf.Lerp(240f, 50f, looseness), damping = Mathf.Lerp(14f, 7f, looseness);
            for (int i = 0; i < Lumps.Length; i++)
            {
                Vector3 shove = -_lumpOffset[i] * stiffness - _lumpVelocity[i] * damping - push * ((0.5f + Lumps[i].w) * looseness * 0.5f);
                _lumpVelocity[i] = frozen ? Vector3.zero : _lumpVelocity[i] + shove * dt;
                _lumpOffset[i] = Vector3.ClampMagnitude(_lumpOffset[i] + _lumpVelocity[i] * dt, Radius * 0.5f);
                _lumpCenter[i] = _roll * ((Vector3)Lumps[i] * Radius) + _lumpOffset[i];
                _lumpRadius[i] = Lumps[i].w * Radius;
            }

            _hitbox?.Span(knot + Vector3.left * (Radius * 0.3f), knot + Vector3.right * (Radius * 0.3f));

            float now = Time.time;
            for (int i = 0; i < _tentacles.Length; i++)
            {
                ClaimantTentacle tentacle = _tentacles[i];
                JobKind job = JobOf(i);
                if (job == JobKind.Severed)
                {
                    // Shot off: it drops where it was, if it was ever seen there (joined late: it's just gone).
                    // Only one that had really grown drops a piece (not one that never was, or barely began).
                    if (!_severed[i] && tentacle.Drawn && _grown[i] > 0.5f) SeveredTentacle.Drop(tentacle, velocity, material, GroundMask);
                    _severed[i] = true;
                    _grown[i] = 0f;
                    tentacle.Show(false);
                    ShowParts(i, false);
                    continue;
                }
                if (_severed[i])   // grown back (or out): it starts again from the knot
                {
                    _severed[i] = false;
                    tentacle.Regrow();
                }
                tentacle.Show(true);

                Vector3 root = RootOf(tentacle, knot);
                if (frozen && tentacle.Drawn)
                {
                    tentacle.StopWork();
                    tentacle.DrawFrozen(root, GroundMask);
                    SpanParts(i, tentacle);
                    continue;
                }
                Vector3? tip = null;
                if (tentacle.Nailed && tentacle.HoldIsThere) tip = tentacle.Hold;   // limp or not
                else if (limp) { }   // everything free
                else if (job == JobKind.Hold)
                    tip = tentacle.Now switch
                    {
                        ClaimantTentacle.State.Holding when tentacle.HoldIsThere => tentacle.Hold,
                        ClaimantTentacle.State.Reaching when tentacle.HoldIsThere => Strike(tentacle, root, knot, now),
                        _ => null,
                    };
                else if (_motor != null && _motor.WorkTarget(i, root, out Vector3 work))
                    tip = tentacle.WorkToward(root, work, dt);   // the person it's after
                if (limp || job == JobKind.Hold || tip == null) tentacle.StopWork();
                tentacle.Draw(root, tip, velocity, dt, limp, limp ? GroundMask : 0);
                SpanParts(i, tentacle);
            }

            ShapeBody();
        }

        /// <summary>
        /// The body surface: the lumps as they are now, and a bulge toward every tentacle that's there (none for one
        /// that's cut off or not grown), turning with the dead body's roll like the tentacle roots do.
        /// </summary>
        private void ShapeBody()
        {
            if (_blob == null) return;
            float radius = Radius;
            for (int i = 0; i < _tentacles.Length; i++)
            {
                ClaimantTentacle tentacle = _tentacles[i];
                bool there = JobOf(i) != JobKind.Severed && !_severed[i];
                _bulgeDirection[i] = _roll * tentacle.Root;
                _bulgeAmount[i] = there ? BulgeLength * radius * _grown[i] : 0f;
                float halfAngle = Mathf.Clamp(Mathf.Atan2(tentacle.Width * BulgeWidth, radius), 0.15f, 0.7f);
                _bulgeCos[i] = Mathf.Cos(halfAngle);
            }
            _blob.Shape(_lumpCenter, _lumpRadius, Lumps.Length, _bulgeDirection, _bulgeAmount, _bulgeCos, _tentacles.Length,
                        BulgeBase * radius, BlobSmoothing * radius);
        }

        /// <summary>The tentacle's hitboxes along its chain, as drawn.</summary>
        private void SpanParts(int i, ClaimantTentacle tentacle)
        {
            if (i >= _parts.GetLength(0)) return;
            for (int p = 0; p < PartRadii.Length; p++)
            {
                _parts[i, p].SetActive(true);
                _parts[i, p].Span(tentacle.Node(PartEnds[p]), tentacle.Node(PartEnds[p + 1]));
            }
        }

        private void ShowParts(int i, bool on)
        {
            if (i >= _parts.GetLength(0)) return;
            for (int p = 0; p < PartRadii.Length; p++) _parts[i, p].SetActive(on);
        }

        /// <summary>Where a reaching tip is now: cocked back toward the knot first, then an arc onto its hold.</summary>
        private static Vector3 Strike(ClaimantTentacle tentacle, Vector3 root, Vector3 knot, float now)
        {
            float s = Mathf.Clamp01((now - tentacle.Start) / tentacle.Duration);
            Vector3 from = knot + tentacle.From;
            Vector3 cocked = root + (from - root) * 0.55f;
            if (s < 0.22f) return Vector3.Lerp(from, cocked, s / 0.22f);
            float u = (s - 0.22f) / 0.78f, e = u * u * (3f - 2f * u);
            return Vector3.Lerp(cocked, tentacle.Hold, e) + tentacle.HoldNormal * (Mathf.Sin(Mathf.PI * u) * 0.35f);
        }
    }
}
