using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Player
{
    /// <summary>
    /// Ground queries, and keeping the ragdoll out of trouble:
    ///   - getting up only where the standing capsule fits (pushed out of walls and vehicles, or a nearby free
    ///     spot, or failing that the last place you stood safely);
    ///   - falling out of the world (below Kill Height): an error, and up at the last safe place at once;
    ///   - seated while down (the server seated us before it heard about the knockdown): up at once, the seat
    ///     wins;
    ///   - the server drops what you're carrying when you're knocked down.
    /// </summary>
    public sealed partial class PlayerRagdoll
    {
        [Header("Safety")]
        [Tooltip("The body falling below this height (m) counts as out of the world: you get up at the last place " +
                 "you stood safely.")]
        [Unit("m")][SerializeField] private float killHeight = -100f;
        [Tooltip("How far (m) to look around for room to stand when the get-up spot is blocked.")]
        [Unit("m")][SerializeField, Min(0.1f)] private float standSearchRadius = 1.5f;

        private Vector3 _lastSafePos;        // owner: last place we stood on solid, unmoving ground
        private bool _snapGetUp;             // owner: the next get-up skips the blend (a teleport)

        // ============================================================
        // OWNER: CHECKS
        // ============================================================

        /// <summary>OWNER, every physics step while up: remember where we last stood safely.</summary>
        private void RememberSafePlace()
        {
            var motor = _player.Motor;
            if (motor == null || !_player.Movement.IsActive || _player.Movement.Platform != null) return;
            if (motor.GroundingStatus.IsStableOnGround) _lastSafePos = transform.position;
        }

        /// <summary>OWNER, every physics step while down: true if something forced us up (and did it).</summary>
        private bool ForcedUp()
        {
            if (_player.IsSeated)
            {
                Debug.LogWarning($"[PlayerRagdoll] {name}: seated while down (the server seated us before it heard " +
                                 "about the knockdown). Up at once; the seat wins.", this);
                _getUpPos = transform.position;
                _snapGetUp = true;
                SetPhase(Phase.GettingUp);
                return true;
            }

            if (PhysPelvis.position.y < killHeight || float.IsNaN(PhysPelvis.position.y))
            {
                Debug.LogError($"[PlayerRagdoll] {name}: the body fell out of the world (below {killHeight} m). " +
                               $"Up at the last safe place, {_lastSafePos}.", this);
                _getUpPos = _lastSafePos;
                _snapGetUp = true;
                SetPhase(Phase.GettingUp);
                return true;
            }
            return false;
        }

        // ============================================================
        // GROUND
        // ============================================================

        /// <summary>What the character can stand on and bump into (the controller's own layers).</summary>
        private LayerMask StandableLayers =>
            _player.Motor != null ? _player.Motor.CollidableLayers : (LayerMask)Physics.DefaultRaycastLayers;

        /// <summary>Our own colliders: the player's, and the physics skeleton's.</summary>
        private bool IsOurs(Collider c) =>
            c.transform.IsChildOf(transform) || (_physRoot != null && c.transform.IsChildOf(_physRoot));

        private static readonly RaycastHit[] GroundHits = new RaycastHit[8];

        /// <summary>The ground under a point (what we could stand on, not us), or a standing hip height below it.</summary>
        private Vector3 GroundUnder(Vector3 point)
        {
            const float above = 0.5f, reach = 3f;
            int count = Physics.RaycastNonAlloc(point + Vector3.up * above, Vector3.down, GroundHits, above + reach,
                                                StandableLayers, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            Vector3 ground = point + Vector3.down * _hipHeight;
            for (int i = 0; i < count; i++)
            {
                if (IsOurs(GroundHits[i].collider)) continue;
                if (GroundHits[i].distance < best)
                {
                    best = GroundHits[i].distance;
                    ground = GroundHits[i].point;
                }
            }
            return ground;
        }

        // ============================================================
        // OWNER: ROOM TO STAND
        // ============================================================

        private static readonly Collider[] StandOverlaps = new Collider[16];
        private static readonly Vector3[] SearchDirections =
        {
            Vector3.forward, Vector3.back, Vector3.left, Vector3.right,
            new Vector3(1, 0, 1).normalized, new Vector3(-1, 0, 1).normalized,
            new Vector3(1, 0, -1).normalized, new Vector3(-1, 0, -1).normalized,
        };

        /// <summary>
        /// Where to stand up near this spot: pushed out of anything the standing capsule overlaps, or the nearest
        /// free spot around it. False if there's no room anywhere nearby.
        /// </summary>
        private bool FindStandingSpot(Vector3 spot, out Vector3 found)
        {
            if (Depenetrate(spot, out found)) return true;

            for (int ring = 1; ring <= 2; ring++)
            {
                float distance = standSearchRadius * ring / 2f;
                foreach (Vector3 direction in SearchDirections)
                {
                    Vector3 candidate = GroundUnder(spot + direction * distance + Vector3.up * _hipHeight);
                    if (!Reachable(spot, candidate) || Blocked(candidate)) continue;
                    found = candidate;
                    return true;
                }
            }
            found = spot;
            return false;
        }

        /// <summary>Push the standing capsule out of what it overlaps (a few rounds). True if it ends up free.</summary>
        private bool Depenetrate(Vector3 spot, out Vector3 result)
        {
            result = spot;
            CapsuleCollider capsule = _player.Motor != null ? _player.Motor.Capsule : null;
            if (capsule == null) return true;

            for (int round = 0; round < 4; round++)
            {
                int count = Overlapping(result);
                if (count == 0) return true;
                for (int i = 0; i < count; i++)
                {
                    Collider other = StandOverlaps[i];
                    if (Physics.ComputePenetration(capsule, result, transform.rotation,
                                                   other, other.transform.position, other.transform.rotation,
                                                   out Vector3 direction, out float distance))
                        result += direction * (distance + 0.01f);
                }
            }
            return Overlapping(result) == 0;
        }

        private bool Blocked(Vector3 spot) => Overlapping(spot) > 0;

        /// <summary>Nothing solid between the two spots at hip height (so we never stand up through a wall).</summary>
        private bool Reachable(Vector3 from, Vector3 to)
        {
            var motor = _player.Motor;
            if (motor == null) return true;
            Vector3 lift = Vector3.up * _hipHeight;
            Vector3 delta = to - from;
            float distance = delta.magnitude;
            if (distance < 0.01f) return true;
            int count = Physics.RaycastNonAlloc(from + lift, delta / distance, GroundHits, distance, StandableLayers,
                                                QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (!IsOurs(GroundHits[i].collider)) return false;
            return true;
        }

        /// <summary>What the standing capsule at this spot overlaps (into StandOverlaps), minus ourselves.</summary>
        private int Overlapping(Vector3 spot)
        {
            var motor = _player.Motor;
            CapsuleCollider capsule = motor != null ? motor.Capsule : null;
            if (capsule == null) return 0;

            // A hair smaller and lifted off the ground, so standing on the floor isn't "overlapping" it.
            float radius = capsule.radius * 0.95f;
            Vector3 bottom = spot + Vector3.up * (capsule.radius + 0.05f);
            Vector3 top = spot + Vector3.up * Mathf.Max(capsule.radius + 0.05f, capsule.height - capsule.radius);
            int count = Physics.OverlapCapsuleNonAlloc(bottom, top, radius, StandOverlaps, StandableLayers,
                                                       QueryTriggerInteraction.Ignore);
            int kept = 0;
            for (int i = 0; i < count; i++)
                if (!IsOurs(StandOverlaps[i])) StandOverlaps[kept++] = StandOverlaps[i];
            return kept;
        }
    }
}
