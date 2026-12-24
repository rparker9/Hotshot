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
        private const float SlowOver = 5f;      // m: with nothing to hit, it slows down over the last of its range...
        private const float SlowTo = 3f;        // m/s: ...to this, and lets go
        private const float Lingers = 0.75f;    // s it stays once it holds nobody
        private const float DeepestBody = 4f;   // m
        private const float NailReach = 3f;     // m behind what it hit: something solid there, and it can be nailed to it
        private const float Buried = 0.3f;      // m of the tip in what it's nailed to
        private const float Tip = 1f;           // m from what it holds to its tip, as the mesh is made

        [Header("Carrying")]
        [Tooltip("How fast it drags off what it hits. Higher = more violent, but limbs can slip through thin walls.")]
        [Unit("m/s")][SerializeField, Min(1f)] private float carrySpeed = 22f;
        [Tooltip("How far it carries them if nothing stops it.")]
        [Unit("m")][SerializeField, Min(1f)] private float carryRange = 25f;
        [Tooltip("How many it can string up. It goes past the rest.")]
        [SerializeField, Min(1)] private int mostCaught = 3;
        [Tooltip("Anything heavier it only sticks in.")]
        [Unit("kg")][SerializeField, Min(1f)] private float mostMass = 400f;

        [Header("Pinned")]
        [Tooltip("How long it holds them once it's stuck.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float holdTime = 4f;
        [Tooltip("How hard a pull tears someone off it. Higher = holds through more; a person's weight is about 800 N.")]
        [Unit("N")][SerializeField, Min(1f)] private float snapForce = 8000f;
        [Tooltip("How much sooner a pinned player gets free for each press of Jump.")]
        [Unit("s")][SerializeField, Min(0f)] private float struggleWorth = 0.6f;
        [Tooltip("How long it stays standing in something it can't carry, or a wall.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float standsFor = 3f;

        private sealed class Caught
        {
            public IWorldBody Body;
            public Rigidbody Part;
            public ConfigurableJoint Joint;
            public INail Nail;   // instead of a part and a joint: it's nailed where it was, not carried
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
        private float _reach;         // m on from there: the last one is held here...
        private float _depth;         // ...and this thick
        private float _gone, _stuckFor, _left;
        private bool _snaps;

        /// <summary>SERVER: how many it holds.</summary>
        public int Holding => _caught.Count;
        /// <summary>SERVER: how long it holds the first of them still (s), or stands there.</summary>
        public float Left => _caught.Count > 0 ? _caught[0].Left : _left;

        /// <summary>SERVER, before it spawns: this is what it hit. That's been hurt already.</summary>
        public void ServerHit(in Impact impact)
        {
            _weapon = impact.Weapon;
            _attacker = impact.Attacker;
            _attackerId = impact.AttackerClientId;
            _mask = impact.Mask;
            _at = impact.Point;
            _way = impact.Direction;
            _left = standsFor;
            transform.SetPositionAndRotation(_at, Quaternion.LookRotation(_way));
            _rb.position = _at;
            _rb.rotation = transform.rotation;

            // Worked out first: caught, a body's pose is the physics' from here on.
            StuckTo place = StuckTo.To(impact.Collider, _at, _way);
            bool carries = Catch(impact.Collider, impact.Point, 0f);
            if (!carries && Nail(impact.Collider, impact.Point)) place = StuckTo.InWorld(_at, _way);
            _now = new Shown { Carrying = carries, Way = _way, Place = place };
        }

        /// <summary>SERVER: what was hit here could be nailed to something solid right behind it.</summary>
        public static bool FindNail(Collider hit, Vector3 point, Vector3 way, int mask, Transform attacker, out RaycastHit wall)
        {
            wall = default;
            IWorldBody body = WorldBodies.Of(hit);
            if (body == null) return false;
            Itself.Clear();
            Itself.Add(body);
            return Ahead(point, way, NailReach, mask, attacker, Itself, out wall, out IWorldBody between) && between == null &&
                   body.CanNail(hit, point, wall.point);
        }

        /// <summary>It can't be carried: nailed to what's behind it, if it can be. The spear goes on into that.</summary>
        private bool Nail(Collider hit, Vector3 point)
        {
            if (!FindNail(hit, point, _way, _mask, _attacker, out RaycastHit wall)) return false;
            IWorldBody body = WorldBodies.Of(hit);
            INail nail = body.ServerNail(hit, point, wall.point, wall.normal, snapForce);
            if (nail == null) return false;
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

            float left = carryRange - _gone;
            if (left <= 0f)
            {
                NetworkObject.Despawn(true);   // lets go of them
                return;
            }
            float speed = Mathf.Lerp(SlowTo, carrySpeed, left / SlowOver);
            float move = speed * dt;

            while (Ahead(_at + _way * _reach, _way, _depth + Lead + move, _mask, _attacker, _met, out RaycastHit hit, out IWorldBody body))
            {
                if (body == null)   // a wall: on until the last one's back is against it
                {
                    float room = hit.distance - _depth;
                    if (room > move) break;
                    Stop(StuckTo.InWorld(_at + _way * Mathf.Max(0f, room), _way));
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
                Stop(StuckTo.To(hit.collider, there, _way));
                return;
            }
            _gone += move;
            _at += _way * move;
            _rb.MovePosition(_at);
        }

        private void Stop(StuckTo place)
        {
            if (!place.OnBody && place.TryPlace(out _at, out _)) _rb.MovePosition(_at);
            foreach (Caught one in _caught) one.Left = holdTime;
            _now.Carrying = false;
            _now.Place = place;
            _shown.Value = _now;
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
            Rigidbody part = body.ServerSkewer(hit, _way * carrySpeed);
            if (part == null) return false;

            bool loose = !part.TryGetComponent(out Joint _);   // one solid thing: it doesn't swing on the spear
            var joint = part.gameObject.AddComponent<ConfigurableJoint>();
            joint.autoConfigureConnectedAnchor = false;
            joint.connectedBody = _rb;
            joint.anchor = part.transform.InverseTransformPoint(point);
            joint.connectedAnchor = Vector3.forward * along;
            joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Locked;
            if (loose) joint.angularXMotion = joint.angularYMotion = joint.angularZMotion = ConfigurableJointMotion.Locked;
            joint.enablePreprocessing = false;   // steadier when a wall and the spear pull it two ways

            _caught.Add(new Caught { Body = body, Part = part, Joint = joint, Left = holdTime });
            _reach = along;
            _depth = depth;
            _now.Reach = along;
            if (IsSpawned) _shown.Value = _now;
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
            for (int i = _caught.Count - 1; i >= 0; i--)
            {
                Caught one = _caught[i];
                one.Left -= dt + one.Body.ServerHeld(pinned: true) * struggleWorth;
                if (one.Left > 0f) continue;
                Release(one);
                _caught.RemoveAt(i);
                _left = Lingers;
            }
            if (_caught.Count > 0) return;
            _left -= dt;
            if (_left <= 0f || !_now.Place.TryPlace(out _, out _)) NetworkObject.Despawn(true);
        }

        /// <summary>Torn off, blown up, despawned, or back on their feet (revived).</summary>
        private void DropLost()
        {
            for (int i = _caught.Count - 1; i >= 0; i--)
            {
                Caught one = _caught[i];
                bool there = one.Nail != null ? one.Nail.Holds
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
