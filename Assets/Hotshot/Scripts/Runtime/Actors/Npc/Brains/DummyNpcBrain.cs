using UnityEngine;
using Hotshot.Actors;
using Hotshot.Characters;
using Hotshot.Core;

namespace Hotshot.Npc
{
    /// <summary>
    /// A test brain, to prove an NPC can be the same character as a player (claude/npc-character-plan.md,
    /// step 4). Not an AI: it picks the nearest live claimant within Engage Range, turns to face them, walks up to Keep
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
        [Tooltip("Only claimants this close (m) are noticed.")]
        [SerializeField, Min(1f)] private float engageRange = 25f;
        [Tooltip("Seconds between looking for the nearest claimant.")]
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
        private IActor _target;
        private float _nextRetarget;
        private float _burstClock;          // counts up through a burst, then a pause, then starts over
        private static RaycastHit[] _hits = new RaycastHit[16];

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
            if (_target == null || !_target.IsSpawned)
            {
                _burstClock = 0f;
                return intent;   // nobody about: stand still, look where we were looking
            }

            // Turn toward the target's eyes, from ours.
            Vector3 from = _self.Sightline.EyePosition;
            Vector3 to = _target.AimPoint;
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
            bool clear = CanSee(from, to, _target.Root);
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

        /// <summary>The nearest one it hunts within Engage Range, or null.</summary>
        private IActor FindTarget()
        {
            IActor nearest = null;
            float best = engageRange * engageRange;
            foreach (IActor actor in ActorRegistry.All)
            {
                if (!Hunts(actor)) continue;
                float distance = (actor.Position - transform.position).sqrMagnitude;
                if (distance >= best) continue;
                best = distance;
                nearest = actor;
            }
            return nearest;
        }

        /// <summary>Live claimants (dead ones stay in the world). Players are left alone on purpose, for now.</summary>
        private static bool Hunts(IActor actor) => actor.Kind == ActorKind.Claimant && !actor.IsDead;

        /// <summary>Nothing but the target between here and there (our own colliders don't count).</summary>
        private bool CanSee(Vector3 from, Vector3 to, Transform target)
        {
            Vector3 delta = to - from;
            float distance = delta.magnitude;
            int count = PhysicsQuery.Raycast(from, delta / distance, ref _hits, distance, Physics.DefaultRaycastLayers);
            float nearest = float.MaxValue;
            Transform first = null;
            for (int i = 0; i < count; i++)
            {
                Transform t = _hits[i].collider.transform;
                if (t.IsChildOf(transform)) continue;   // us
                if (_hits[i].distance < nearest)
                {
                    nearest = _hits[i].distance;
                    first = t;
                }
            }
            return first == null || first.IsChildOf(target);
        }
    }
}
