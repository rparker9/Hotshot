using UnityEngine;
using Hotshot.Combat;
using Hotshot.Core;
using Hotshot.Vehicles;
using Hotshot.World;

namespace Hotshot.Characters
{
    /// <summary>
    /// Damage from impacts. The SERVER decides, every physics step:
    ///   - limp (knocked down, not downed or dead): the body losing a lot of speed at once (it hit the ground or a wall,
    ///     not sliding along it). Covers the Zero-G drop, claimant throws, being thrown off a deck, the landing after a
    ///     truck hit;
    ///   - standing: a hard landing (the owner reports it, as for knockdowns: CharacterRagdoll.Triggers.cs);
    ///   - hit by a vehicle: from its speed where it touches you (the landing after hurts on top);
    ///   - seated: the vehicle losing a lot of speed at once (a crash).
    /// A loss of speed counts once: within Impact Window of its start, only the hardest part of it does damage.
    /// Nobody caused it (AttackerClientId = VehicleDamage.NoAttacker). Downed and dead characters take none.
    /// Thrown about by their own havoc core, it leaves them at least 1 health (Elements.IsSparedByHavoc).
    /// A knockdown happens before its damage, so going down from it keeps the launch.
    /// </summary>
    public sealed partial class CharacterRagdoll
    {
        public enum ImpactKind : byte { Landing, Limp, VehicleHit, Crash }

        [Header("Impact damage: falls and limp impacts")]
        [Tooltip("Speed (m/s) lost at once below which a landing or a limp impact does no damage. 9 m/s is a fall of " +
                 "about 4 m. Lower = smaller drops hurt.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float impactDamageStart = 9f;
        [Tooltip("Damage per m/s above Impact Damage Start. At 8, a 10 m fall does about 40, 20 m about 85.")]
        [SerializeField, Min(0f)] private float impactDamagePerSpeed = 8f;
        [Tooltip("A loss of speed counts as one impact for this long (s) from its start: only the hardest part of it hurts. " +
                 "Higher = a tumble's bounces add up less; lower = a sharp hit has to happen in one or two steps.")]
        [Unit("s")][SerializeField, Min(0.02f)] private float impactWindow = 0.15f;

        [Header("Impact damage: hit by a vehicle")]
        [Tooltip("Vehicle speed (m/s) where it touches you above which the hit does damage. Keep it at Vehicle Hit Speed " +
                 "(where knockdowns start) or above.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float vehicleDamageStart = 6f;
        [Tooltip("Damage per m/s above Vehicle Damage Start. At 3, 50 km/h does about 25, 90 km/h about 55 (plus the landing).")]
        [SerializeField, Min(0f)] private float vehicleDamagePerSpeed = 3f;

        [Header("Impact damage: seated in a crash")]
        [Tooltip("Speed (m/s) the vehicle you're in loses at once below which a crash doesn't hurt you.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float crashDamageStart = 10f;
        [Tooltip("Damage per m/s above Crash Damage Start. At 2, a 30 m/s head-on does about 40.")]
        [SerializeField, Min(0f)] private float crashDamagePerSpeed = 2f;

        /// <summary>A sudden loss of speed, counted once: the hardest part of it within the window does the damage.</summary>
        private struct ImpactWatch
        {
            private float _peak, _peakTime, _dealt;

            public void Reset(float speed, float now)
            {
                _peak = speed;
                _peakTime = now;
                _dealt = 0f;
            }

            /// <summary>The damage newly due this step (0 if none), and the speed lost so far in this impact.</summary>
            public float Step(float speed, float now, float window, float start, float perSpeed, out float lost)
            {
                lost = 0f;
                if (speed >= _peak || now - _peakTime > window)
                {
                    Reset(speed, now);
                    return 0f;
                }
                lost = _peak - speed;
                float total = Mathf.Max(0f, lost - start) * perSpeed;
                float due = total - _dealt;
                if (due <= 0f) return 0f;
                _dealt = total;
                return due;
            }
        }

        private ImpactWatch _limpWatch;
        private bool _limpWatchFresh = true;   // just went limp: the first step only sets the watch
        private ImpactWatch _seatWatch;
        private Rigidbody _seatWatched;

        // Debug: the last impact that did damage
        private ImpactKind _lastImpactKind;
        private float _lastImpactSpeed, _lastImpactDamage, _lastImpactTime = -1f;

        /// <summary>SERVER, every physics step while down (not downed): the body hit something hard.</summary>
        private void ServerCheckLimpImpact()
        {
            float speed = WorldBodies.VelocityOf(_phys).magnitude;
            if (_limpWatchFresh)
            {
                _limpWatchFresh = false;
                _limpWatch.Reset(speed, Time.time);
                return;
            }
            float due = _limpWatch.Step(speed, Time.time, impactWindow, impactDamageStart, impactDamagePerSpeed, out float lost);
            if (due > 0f) ServerImpactDamage(ImpactKind.Limp, due, lost, Center, Vector3.down);
        }

        /// <summary>SERVER, every physics step while seated: the vehicle crashed.</summary>
        private void ServerCheckSeatedCrash()
        {
            VehicleSeating seating = _player.SeatVehicle;
            Rigidbody body = seating != null ? seating.GetComponentInParent<Rigidbody>() : null;
            if (body == null)
            {
                _seatWatched = null;
                return;
            }
            float speed = body.linearVelocity.magnitude;
            if (body != _seatWatched)
            {
                _seatWatched = body;
                _seatWatch.Reset(speed, Time.time);
                return;
            }
            float due = _seatWatch.Step(speed, Time.time, impactWindow, crashDamageStart, crashDamagePerSpeed, out float lost);
            if (due > 0f) ServerImpactDamage(ImpactKind.Crash, due, lost, transform.position, body.transform.forward);
        }

        /// <summary>SERVER: landed standing at this speed (m/s), already knocked down if it was hard enough.</summary>
        private void ServerLandingDamage(float speed)
        {
            float damage = Mathf.Max(0f, speed - impactDamageStart) * impactDamagePerSpeed;
            if (damage > 0f) ServerImpactDamage(ImpactKind.Landing, damage, speed, transform.position, Vector3.down);
        }

        /// <summary>SERVER: hit by a vehicle going this fast (m/s) where it touched, already knocked down.</summary>
        private void ServerVehicleHitDamage(float speed, Vector3 point, Vector3 direction)
        {
            float damage = Mathf.Max(0f, speed - vehicleDamageStart) * vehicleDamagePerSpeed;
            if (damage > 0f) ServerImpactDamage(ImpactKind.VehicleHit, damage, speed, point, direction);
        }

        private void ServerImpactDamage(ImpactKind kind, float amount, float speed, Vector3 point, Vector3 direction)
        {
            Health health = _player.Health;
            if (health == null) return;   // nothing to hurt (CharacterRoot warns about a missing Health)
            if (_player.Life != null && !_player.Life.IsAlive) return;   // downed: bleeding out already; dead: nothing

            if (kind is ImpactKind.Limp or ImpactKind.Landing && health.TryGetComponent(out Elements elements) && elements.IsSparedByHavoc)
            {
                amount = Mathf.Min(amount, (health.Current - 1f) / elements.Brittle);
                if (amount <= 0f) return;
            }

            _lastImpactKind = kind;
            _lastImpactSpeed = speed;
            _lastImpactDamage = amount;
            _lastImpactTime = Time.time;

            health.ServerApplyDamage(new DamageInfo
            {
                Amount = amount,
                Point = point,
                Direction = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.down,
                AttackerClientId = VehicleDamage.NoAttacker,
            });
        }

        /// <summary>Debug: the last impact that hurt, on the server.</summary>
        private void DebugImpactRow(DebugSheet sheet)
        {
            if (!IsServer || _lastImpactTime < 0f) return;
            string kind = _lastImpactKind switch
            {
                ImpactKind.Landing => "landing", ImpactKind.Limp => "limp", ImpactKind.VehicleHit => "vehicle hit", _ => "crash",
            };
            float ago = Time.time - _lastImpactTime;
            sheet.Row("Impact", $"{kind} {_lastImpactSpeed:0.0} m/s: {_lastImpactDamage:0} dmg, {ago:0.0}s ago",
                      ago < 3f ? DebugStyle.Warn : (Color?)null);
        }
    }
}
