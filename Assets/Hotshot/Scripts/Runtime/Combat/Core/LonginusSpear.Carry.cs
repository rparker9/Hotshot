using System.Collections.Generic;
using UnityEngine;
using Hotshot.Core;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>SERVER: running things through, dragging them off, and holding them where it ends up.</summary>
    public sealed partial class LonginusSpear
    {
        private const float Lead = 0.15f;       // m past the last one's back: how close the next has to be to be caught
        private const float Settle = 0.5f;      // s after it stops: the slam doesn't snap the pin
        private const float FastestFall = 30f;  // m/s: any faster and limbs slip through thin floors
        private const float TurnMost = 360f;    // degrees/s: thrown straight up, it tips over at the top instead of flipping
        private const float Lingers = 0.75f;    // s it stays once it holds nobody
        private const float DeepestBody = 4f;   // m
        private const float NailReach = 3f;     // m behind what it hit: something solid there, and it can be nailed to it
        private const float Buried = 0.3f;      // m of the tip in what it's nailed to
        private const float EndSlack = 0.15f;   // s: how far off the others may be about when it lets go
        private const float Tip = 0.6f;           // m from what it holds to its tip, as the mesh is made

        [Header("Carrying")]
        [Tooltip("How fast it drags off what it hits. Higher = more violent, but limbs can slip through thin walls.")]
        [Unit("m/s")][SerializeField, Min(1f)] private float carrySpeed = 22f;
        [Tooltip("How hard it's dragged down with something on it. Higher = a shorter, steeper arc into the ground; 0 = dead straight. " +
                 "Normal gravity is 9.81.")]
        [Unit("m/s²")][SerializeField, Min(0f)] private float carryGravity = 20f;
        [Tooltip("How far it carries them, falling included, before it gives up and lets go. Only a limit for falls into nothing.")]
        [Unit("m")][SerializeField, Min(1f)] private float carryRange = 60f;
        [Tooltip("How many it can string up. It goes past the rest.")]
        [SerializeField, Min(1)] private int mostCaught = 3;
        [Tooltip("Anything heavier it only sticks in.")]
        [Unit("kg")][SerializeField, Min(1f)] private float mostMass = 400f;

        [Header("Pinned")]
        [Tooltip("How long it holds them once it's stuck.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float holdTime = 4f;
        [Tooltip("How hard a pull tears someone off it. Higher = holds through more; a person's weight is about 800 N.")]
        [Unit("N")][SerializeField, Min(1f)] private float snapForce = 8000f;
        [Tooltip("Pinned to the vehicle: how hard it has to speed up, brake or swerve before that shakes them loose. Higher = they stay " +
                 "on through more. Hard cornering is about 10.")]
        [Unit("m/s²")][SerializeField, Min(0f)] private float shakeStart = 8f;
        [Tooltip("How much sooner they come off for each m/s of a swerve or crash beyond that. Higher = shaken off faster.")]
        [Unit("s")][SerializeField, Min(0f)] private float shakeWorth = 0.3f;
        [Tooltip("How long it stays standing in something it can't carry, or a wall.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float standsFor = 3f;

        private sealed class Caught
        {
            public IWorldBody Body;
            public Rigidbody Part;
            public ConfigurableJoint Joint;
            public INail Nail;   // instead of a part and a joint: it's nailed where it was, not carried
            public float Along;  // m on from the first one
            public float Left;   // s
        }

        private static RaycastHit[] _ahead = new RaycastHit[32];
        private static readonly HashSet<IWorldBody> Itself = new();

        private readonly List<Caught> _caught = new();
        private readonly HashSet<IWorldBody> _met = new();   // caught, or gone past: not looked at again
        private WeaponDefinition _weapon;
        private Transform _attacker;
        private ulong _attackerId;
        private int _mask;
        private Vector3 _at, _way;    // the first one it caught is held here
        private Vector3 _velocity;    // while it carries
        private float _reach;         // m on from there: the last one is held here...
        private float _depth;         // ...and this thick
        private float _gone, _stuckFor, _left;
        private bool _snaps;
        private Rigidbody _on;        // the vehicle they're pinned to...
        private bool _rides;          // ...if they are (it may be destroyed)
        private Vector3 _onVelocity, _shake;

        /// <summary>SERVER: how many it holds.</summary>
        public int Holding => _caught.Count;
        /// <summary>SERVER: how long it holds the first of them still (s), or stands there.</summary>
        public float Left => _caught.Count > 0 ? _caught[0].Left : _left;

        /// <summary>SERVER: how hard what it's pinned to is throwing it about (m/s²). 0 in a wall.</summary>
        public float Shake => _shake.magnitude;

        /// <summary>SERVER, before it spawns: this is what it hit. That's been hurt already.</summary>
        public void ServerHit(in Impact impact)
        {
            _weapon = impact.Weapon;
            _attacker = impact.Attacker;
            _attackerId = impact.AttackerClientId;
            _mask = impact.Mask;
            _at = impact.Point;
            _way = impact.Direction;
            _velocity = _way * carrySpeed;
            _left = standsFor;
            transform.SetPositionAndRotation(_at, Quaternion.LookRotation(_way));
            _rb.position = _at;
            _rb.rotation = transform.rotation;

            // Worked out first: caught, a body's pose is the physics' from here on.
            StuckTo place = StuckTo.To(impact.Collider, _at, _way);
            bool carries = Catch(impact.Collider, impact.Point, 0f);
            bool hard = WorldBodies.Of(impact.Collider) is not { PinsTo: null };
            float surface = 0f;
            Vector3 normal = impact.Normal;
            if (!carries && Nail(impact.Collider, impact.Point, out RaycastHit wall))
            {
                place = _rides ? StuckTo.To(wall.collider, _at, _way) : StuckTo.InWorld(_at, _way);
                hard = true;
                surface = Tip - Buried;
                normal = wall.normal;
            }
            _now = new Shown { Carrying = carries, Place = place, Hard = hard, Surface = surface, Normal = normal };
        }

        /// <summary>SERVER: what was hit here could be nailed to something solid right behind it.</summary>
        public static bool FindNail(Collider hit, Vector3 point, Vector3 way, int mask, Transform attacker, out RaycastHit wall)
        {
            wall = default;
            IWorldBody body = WorldBodies.Of(hit);
            if (body == null) return false;
            Itself.Clear();
            Itself.Add(body);
            return Ahead(point, way, NailReach, mask, attacker, Itself, out wall, out IWorldBody between) &&
                   (between == null || between.PinsTo != null) &&
                   body.CanNail(hit, point, wall.point);
        }

        /// <summary>It can't be carried: nailed to what's behind it, if it can be. The spear goes on into that.</summary>
        private bool Nail(Collider hit, Vector3 point, out RaycastHit wall)
        {
            if (!FindNail(hit, point, _way, _mask, _attacker, out wall)) return false;
            IWorldBody body = WorldBodies.Of(hit);
            INail nail = body.ServerNail(hit, point, wall, snapForce);
            if (nail == null) return false;
            RideOn(WorldBodies.Of(wall.collider)?.PinsTo);
            _caught.Add(new Caught { Body = body, Nail = nail, Left = holdTime });
            _at = wall.point - _way * (Tip - Buried);
            transform.position = _at;
            _rb.position = _at;
            return true;
        }

        private void FixedUpdate()
        {
            if (!IsSpawned || !IsServer) return;
            float dt = Time.fixedDeltaTime;
            DropLost();
            if (_now.Carrying) Fly(dt);
            else Hold(dt);
            if (!IsSpawned) return;   // it just went
            Send();
            SendEnd();
        }

        // ============================================================
        // FLYING
        // ============================================================

        private void Fly(float dt)
        {
            if (_caught.Count == 0)   // blown up on the way, or torn off
            {
                NetworkObject.Despawn(true);
                return;
            }
            foreach (Caught one in _caught) one.Body.ServerHeld(pinned: false);

            if (_gone >= carryRange)
            {
                NetworkObject.Despawn(true);   // lets go of them
                return;
            }
            _velocity = Vector3.ClampMagnitude(_velocity + Vector3.down * (carryGravity * dt), Mathf.Max(FastestFall, carrySpeed));
            Vector3 next = _at + _velocity * dt;
            Vector3 way = Turned(_way, _velocity, dt);

            while (true)
            {
                // Where the last one goes this step, tipping over included.
                Vector3 from = _at + _way * _reach;
                Vector3 path = next + way * _reach - from;
                float move = path.magnitude;
                if (!Ahead(from, move > 0.0001f ? path / move : way, _depth + Lead + move, _mask, _attacker, _met, out RaycastHit hit, out IWorldBody body))
                    break;

                Rigidbody pinsTo = body?.PinsTo;
                if (body == null || pinsTo != null)   // a wall, or the vehicle: on until the last one's back is against it
                {
                    float room = hit.distance - _depth;
                    if (room > move) break;
                    float share = move > 0.0001f ? Mathf.Clamp01(room / move) : 0f;
                    Vector3 end = Vector3.Lerp(_at, next, share);
                    _way = Vector3.Slerp(_way, way, share).normalized;
                    if (pinsTo != null) PinTo(pinsTo, end);
                    Stop(pinsTo != null ? StuckTo.To(hit.collider, end, _way) : StuckTo.InWorld(end, _way), hard: true,
                         surface: _reach + hit.distance - Mathf.Max(0f, room), hit.normal);
                    return;
                }
                if (_caught.Count >= mostCaught)
                {
                    _met.Add(body);
                    continue;
                }
                Hurt(hit);
                if (Catch(hit.collider, hit.point, _reach + hit.distance)) continue;
                if (hit.collider.TryGetComponent(out Hitbox limb) && limb.Part == Hitbox.BodyPart.Tentacle)
                    continue;   // a tentacle: cut through, and on past it

                // Too big, or can't be held: it ends up in that, without them.
                ReleaseAll();
                Vector3 there = hit.point - _way * _reach;
                Stop(StuckTo.To(hit.collider, there, _way), hard: false, surface: _reach, hit.normal);
                return;
            }
            _gone += Vector3.Distance(_at, next);
            _at = next;
            _way = way;
            MoveSpear();
        }

        private static Vector3 Turned(Vector3 way, Vector3 velocity, float dt) =>
            velocity.sqrMagnitude < 0.01f ? way : Vector3.RotateTowards(way, velocity.normalized, TurnMost * Mathf.Deg2Rad * dt, 0f).normalized;

        /// <summary>With what it holds. Tipped over from how it was, never rolled: a roll would wrench them round.</summary>
        private void MoveSpear()
        {
            _rb.MovePosition(_at);
            _rb.MoveRotation(Quaternion.FromToRotation(_rb.rotation * Vector3.forward, _way) * _rb.rotation);
        }

        private void RideOn(Rigidbody on)
        {
            _on = on;
            _rides = on != null;
            if (_rides) _onVelocity = on.GetPointVelocity(_at);
        }

        /// <summary>Into the vehicle: from here on that holds them, not the spear, so they move with it and it feels their weight.</summary>
        private void PinTo(Rigidbody on, Vector3 end)
        {
            RideOn(on);
            foreach (Caught one in _caught)
            {
                if (one.Joint == null) continue;
                ConfigurableJoint old = one.Joint;
                one.Joint = Join(one.Part, old.anchor, on, Quaternion.Inverse(on.rotation) * (end + _way * one.Along - on.position),
                                 old.angularXMotion == ConfigurableJointMotion.Locked);
                old.xMotion = old.yMotion = old.zMotion = ConfigurableJointMotion.Free;   // it's only gone at the end of the frame
                old.angularXMotion = old.angularYMotion = old.angularZMotion = ConfigurableJointMotion.Free;
                Destroy(old);
            }
        }

        private static ConfigurableJoint Join(Rigidbody part, Vector3 anchor, Rigidbody to, Vector3 there, bool stiff)
        {
            var joint = part.gameObject.AddComponent<ConfigurableJoint>();
            joint.autoConfigureConnectedAnchor = false;
            joint.connectedBody = to;
            joint.anchor = anchor;
            joint.connectedAnchor = there;
            joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Locked;
            if (stiff) joint.angularXMotion = joint.angularYMotion = joint.angularZMotion = ConfigurableJointMotion.Locked;
            joint.enablePreprocessing = false;   // steadier when a wall and the spear pull it two ways
            return joint;
        }

        private void Stop(StuckTo place, bool hard, float surface, Vector3 normal)
        {
            if (!place.OnBody && place.TryPlace(out _at, out _)) MoveSpear();
            foreach (Caught one in _caught) one.Left = holdTime;
            _now.Carrying = false;
            _now.Place = place;
            _now.Hard = hard;
            _now.Surface = surface;
            _now.Normal = normal;
            Send();
            SendEnd();
        }

        /// <summary>To every machine, if anything has changed.</summary>
        private void Send()
        {
            _now.Holds = (byte)_caught.Count;
            _now.At = NetworkManager.ServerTime.Time;
            _now.Velocity = _velocity;
            if (!_now.Equals(_shown.Value)) _shown.Value = _now;
        }

        /// <summary>When it lets go of the last of them, or goes: it dims toward that. Only sent when that moves.</summary>
        private void SendEnd()
        {
            if (_now.Carrying) return;
            float left = _caught.Count > 0 ? 0f : _left;
            foreach (Caught one in _caught) left = Mathf.Max(left, one.Left);
            double ends = NetworkManager.ServerTime.Time + left;
            if (System.Math.Abs(ends - _ends.Value) > EndSlack) _ends.Value = ends;
        }

        /// <summary>The nearest thing in the way, past the bodies it has met: another body, or (null) something solid.</summary>
        private static bool Ahead(Vector3 from, Vector3 way, float distance, int mask, Transform attacker, HashSet<IWorldBody> met,
                                  out RaycastHit hit, out IWorldBody body)
        {
            hit = default;
            body = null;
            int count;
            while ((count = Physics.RaycastNonAlloc(from, way, _ahead, distance, mask, QueryTriggerInteraction.Ignore)) == _ahead.Length)
                _ahead = new RaycastHit[_ahead.Length * 2];   // full: there may be more
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                if (found && _ahead[i].distance >= hit.distance) continue;
                if (attacker != null && _ahead[i].collider.transform.IsChildOf(attacker)) continue;
                IWorldBody thing = WorldBodies.Of(_ahead[i].collider);
                if (thing != null && met.Contains(thing)) continue;
                hit = _ahead[i];
                body = thing;
                found = true;
            }
            return found;
        }

        /// <summary>The next ones it runs through: the weapon's damage, as the first took from the projectile.</summary>
        private void Hurt(RaycastHit hit)
        {
            if (!hit.collider.TryGetComponent(out Hitbox hitbox) || hitbox.Owner == null || !hitbox.Owner.DamagedByPlayers) return;
            if (hitbox.Owner.IsPlayer && _weapon.shot is ProjectileShot { sparesPlayers: true }) return;
            hitbox.Owner.ServerApplyDamage(new DamageInfo
            {
                Amount = _weapon.damage.amount * hitbox.Multiplier,
                Point = hit.point,
                Direction = _way,
                AttackerClientId = _attackerId,
                Hitbox = hitbox,
                Attacker = _attacker,
            });
        }

        // ============================================================
        // HOLDING
        // ============================================================

        /// <summary>Run through at this point: off with it. False: it can't be carried.</summary>
        /// <param name="along">m on from the first one.</param>
        private bool Catch(Collider hit, Vector3 point, float along)
        {
            IWorldBody body = WorldBodies.Of(hit);
            if (body == null) return false;
            _met.Add(body);
            if (body.IsInside || body.Mass > mostMass) return false;
            if (hit.GetComponentInParent<Elements>() is { IsGone: true }) return false;   // the hit blew it up

            float depth = Thickness(hit, point);
            Rigidbody part = body.ServerSkewer(hit, _velocity);
            if (part == null) return false;

            bool loose = !part.TryGetComponent(out Joint _);   // one solid thing: it doesn't swing on the spear
            ConfigurableJoint joint = Join(part, part.transform.InverseTransformPoint(point), _rb, Vector3.forward * along, stiff: loose);

            _caught.Add(new Caught { Body = body, Part = part, Joint = joint, Along = along, Left = holdTime });
            _reach = along;
            _depth = depth;
            _now.Reach = along;
            if (IsSpawned) Send();
            return true;
        }

        /// <summary>From where it went in to where it comes out (m).</summary>
        private float Thickness(Collider hit, Vector3 point) =>
            hit.Raycast(new Ray(point + _way * DeepestBody, -_way), out RaycastHit back, DeepestBody) ? DeepestBody - back.distance : 0f;

        private void Hold(float dt)
        {
            _stuckFor += dt;
            if (!_snaps && _stuckFor >= Settle)
            {
                _snaps = true;
                foreach (Caught one in _caught)
                    if (one.Joint != null) one.Joint.breakForce = snapForce;
            }
            float shaken = Shaken(dt);
            for (int i = _caught.Count - 1; i >= 0; i--)
            {
                Caught one = _caught[i];
                one.Body.ServerHeld(pinned: true, on: _on);
                one.Left -= dt + shaken;
                if (one.Left > 0f) continue;
                Release(one);
                _caught.RemoveAt(i);
                _left = Lingers;
            }
            if (_caught.Count > 0) return;
            _left -= dt;
            if (_left <= 0f || !_now.Place.TryPlace(out _, out _)) NetworkObject.Despawn(true);
        }

        /// <summary>How much sooner they come off (s) for how the vehicle threw them about this step.</summary>
        private float Shaken(float dt)
        {
            if (_on == null) return 0f;
            Vector3 velocity = _on.GetPointVelocity(transform.position);
            Vector3 change = (velocity - _onVelocity) / dt;
            _onVelocity = velocity;
            if (!_snaps) return 0f;   // the slam itself
            _shake = Vector3.Lerp(_shake, change, 1f - Mathf.Exp(-12f * dt));   // a bump in the road is over before it counts
            return Mathf.Max(0f, _shake.magnitude - shakeStart) * shakeWorth * dt;
        }

        /// <summary>Torn off, blown up, despawned, or back on their feet (revived).</summary>
        private void DropLost()
        {
            for (int i = _caught.Count - 1; i >= 0; i--)
            {
                Caught one = _caught[i];
                bool there = _rides && _on == null ? false   // the vehicle is gone
                    : one.Nail != null ? one.Nail.Holds
                    : one.Joint != null && one.Part != null && one.Part.gameObject.activeInHierarchy &&
                      !(one.Part.GetComponentInParent<Elements>() is { IsGone: true });
                if (there) continue;
                Release(one);
                _caught.RemoveAt(i);
                _left = Lingers;
            }
        }

        private void ReleaseAll()
        {
            foreach (Caught one in _caught) Release(one);
            _caught.Clear();
        }

        private static void Release(Caught one)
        {
            one.Nail?.Release();
            if (one.Joint != null) Destroy(one.Joint);
            if (one.Part != null && !one.Part.isKinematic) one.Part.WakeUp();
        }
    }
}
