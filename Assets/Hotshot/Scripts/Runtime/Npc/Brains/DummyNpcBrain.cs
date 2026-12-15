using System.Collections.Generic;
using UnityEngine;
using Hotshot.Characters;
using Hotshot.Claimants;
using Hotshot.Combat;

namespace Hotshot.Npc
{
    /// <summary>
    /// A test brain, to prove an NPC can be the same character as a player (claude/npc-character-plan.md,
    /// step 4). Not an AI: it picks the nearest player within Engage Range, turns to face them, walks up to Keep
    /// Distance (unless it's standing on a vehicle), aims down sights once it's facing them with a clear line of
    /// sight, and fires in bursts. When a family runs dry it moves on to the next one.
    ///
    /// Runs on the server only (IOwnerOnly: the server owns NPCs, so CharacterRoot switches it on there). Leave it
    /// unticked in the prefab, like every switched part.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterRoot))]
    public sealed class DummyNpcBrain : MonoBehaviour, IOwnerOnly, ICharacterBrain
    {
        [Header("Who")]
        [Tooltip("Only players this close (m) are noticed.")]
        [SerializeField, Min(1f)] private float engageRange = 25f;
        [Tooltip("Seconds between looking for the nearest player.")]
        [SerializeField, Min(0.05f)] private float retargetInterval = 0.5f;

        [Header("Moving")]
        [Tooltip("Walks toward the target until this close (m). Standing on a vehicle, it doesn't walk at all.")]
        [SerializeField, Min(0f)] private float keepDistance = 6f;

        [Header("Aiming")]
        [Tooltip("How fast it turns toward the target (degrees per second).")]
        [SerializeField, Min(1f)] private float turnSpeed = 240f;
        [Tooltip("Aims down sights (and so can fire) once it's within this many degrees of the target.")]
        [SerializeField, Range(0.5f, 45f)] private float aimTolerance = 6f;

        [Header("Firing")]
        [Tooltip("Seconds of firing per burst.")]
        [SerializeField, Min(0.05f)] private float burstTime = 0.8f;
        [Tooltip("Seconds between bursts.")]
        [SerializeField, Min(0f)] private float burstPause = 1.5f;
        [Tooltip("Trigger pulls per second during a burst (semi-auto guns need the trigger let go between shots).")]
        [SerializeField, Min(1f)] private float tapsPerSecond = 6f;

        private CharacterRoot _self;
        private Component _target;
        private float _nextRetarget;
        private float _burstClock;          // counts up through a burst, then a pause, then starts over
        private static readonly List<CharacterRoot> Everyone = new();
        private static readonly RaycastHit[] Hits = new RaycastHit[16];

        public bool IsPlayerControlled => false;

        private void Awake() => _self = GetComponent<CharacterRoot>();

        public CharacterIntent Think(float deltaTime)
        {
            var intent = new CharacterIntent();
            if (_self.Aim == null || _self.Sightline == null) return intent;   // CharacterRoot reports missing parts

            if (Time.time >= _nextRetarget)
            {
                _nextRetarget = Time.time + retargetInterval;
                _target = FindTarget();
            }
            if (_target == null)
            {
                _burstClock = 0f;
                return intent;   // nobody about: stand still, look where we were looking
            }

            // Turn toward the target's eyes, from ours.
            Vector3 from = _self.Sightline.EyePosition;
            Vector3 to = TargetPoint(_target);
            Vector3 dir = to - from;
            float distance = dir.magnitude;
            if (distance < 0.01f) return intent;
            dir /= distance;

            float wantYaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            float wantPitch = -Mathf.Asin(Mathf.Clamp(dir.y, -1f, 1f)) * Mathf.Rad2Deg;   // down = positive
            float yaw = Mathf.MoveTowardsAngle(_self.Aim.WorldYaw, wantYaw, turnSpeed * deltaTime);
            float pitch = Mathf.MoveTowards(_self.Aim.PitchDegrees, wantPitch, turnSpeed * deltaTime);
            intent.Look = LookMode.At;
            intent.LookYaw = yaw;
            intent.LookPitch = pitch;

            // Walk up, unless riding a vehicle (walking would take it off the back).
            bool onVehicle = _self.Movement != null && _self.Movement.Platform != null;
            if (!onVehicle && distance > keepDistance) intent.Move = Vector2.up;   // forward = where it's aiming

            // Aim down sights once facing them with a clear view; fire in bursts while aimed.
            bool facing = Mathf.Abs(Mathf.DeltaAngle(yaw, wantYaw)) < aimTolerance
                       && Mathf.Abs(pitch - wantPitch) < aimTolerance;
            bool clear = CanSee(from, to, _target);
            intent.Aim = facing && clear;

            CharacterShooting gun = _self.Shooting;
            if (gun != null && gun.Weapon != null && gun.Ammo <= 0)
                intent.SwitchWeapon = true;   // out of this family's rounds: the next family

            if (intent.Aim)
            {
                _burstClock += deltaTime;
                if (_burstClock > burstTime + burstPause) _burstClock = 0f;
                bool inBurst = _burstClock < burstTime;
                bool trigger = (_burstClock * tapsPerSecond) % 1f < 0.5f;   // pull, let go, pull...
                intent.Fire = inBurst && trigger;
            }
            else
            {
                _burstClock = 0f;
            }
            return intent;
        }

        /// <summary>The nearest live claimant, else the nearest player (a person, spawned, not knocked down) within Engage Range, or null.</summary>
        private Component FindTarget()
        {
            // The nearest live claimant within Engage Range (dead ones stay in the world, so skip them).
            ClaimantMotor nearestClaimant = null;
            float claimantDistance = engageRange * engageRange;
            foreach (ClaimantMotor claimant in FindObjectsByType<ClaimantMotor>())
            {
                if (!claimant.IsSpawned || claimant.Situation == ClaimantSituation.Dead) continue;
                float d = (claimant.transform.position - transform.position).sqrMagnitude;
                if (d >= claimantDistance) continue;
                claimantDistance = d;
                nearestClaimant = claimant;
            }
            if (nearestClaimant != null) return nearestClaimant;

            // Otherwise, return null
            return null;

            // The nearest player within Engage Range (spawned, not knocked down).
            /*
            Everyone.Clear();
            Everyone.AddRange(FindObjectsByType<CharacterRoot>());

            CharacterRoot best = null;
            float bestDistance = engageRange * engageRange;
            foreach (CharacterRoot other in Everyone)
            {
                if (other == null || other == _self || !other.IsSpawned || !other.IsPlayerControlled) continue;
                if (other.Ragdoll != null && other.Ragdoll.IsDownSynced) continue;
                float d = (other.transform.position - transform.position).sqrMagnitude;
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = other;
                }
            }
            return best;
            */
        }

        /// <summary>Where to aim: a character's upper chest, or the claimant's first arm that's still on.</summary>
        private static Vector3 TargetPoint(Component target)
        {
            if (target is CharacterRoot character && character.Sightline != null && character.Sightline.IsReady)
                return character.Sightline.EyePosition + Vector3.down * 0.3f;

            var part = target is ClaimantMotor ? target.GetComponentInChildren<Hitbox>() : null;
            return part != null ? part.transform.position : target.transform.position + Vector3.up * 1.4f;
        }

        /// <summary>Nothing but the target between here and there (our own colliders don't count).</summary>
        private bool CanSee(Vector3 from, Vector3 to, Component target)
        {
            Vector3 delta = to - from;
            float distance = delta.magnitude;
            int count = Physics.RaycastNonAlloc(from, delta / distance, Hits, distance, Physics.DefaultRaycastLayers,
                                                QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            Transform first = null;
            for (int i = 0; i < count; i++)
            {
                Transform t = Hits[i].collider.transform;
                if (t.IsChildOf(transform)) continue;   // us
                if (Hits[i].distance < nearest)
                {
                    nearest = Hits[i].distance;
                    first = t;
                }
            }
            return first == null || first.IsChildOf(target.transform);
        }
    }
}
