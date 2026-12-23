using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// Havoc (dark energy): gravity goes wild for one body. SERVER: for a while it falls hard one way, then another, at uneven
    /// moments, helpless. The way is random, but leans toward other bodies and toward walls, so things crash instead of sailing
    /// off. Then ordinary gravity is back and it drops.
    ///   - The crashes do the damage: a sudden loss of speed. Bodies with crash damage of their own (characters, vehicles:
    ///     IWorldBody.HurtsItselfCrashing) see to it themselves; here it's for the rest, claimants.
    ///   - Too big to throw (a vehicle): only shoved about sideways, with its driver still in control.
    ///   - In a field (zero-g, a gravity well), the field moves it and havoc waits (FieldClaims).
    /// A loose HavocCore throws bodies itself, one lash at a time (ServerLash); in the wake of a flying one, or from the console's
    /// havoc, they turn by themselves.
    /// The others see it through the body's own sync, with dark lightning crawling over it that cracks
    /// each time it turns by itself.
    /// </summary>
    public sealed partial class Elements
    {
        private const float TowardBody = 0.35f, TowardWall = 0.35f;   // chance of each; the rest is anywhere
        private const float SharpTurn = 60f;       // degrees: the least it changes by, falling anywhere
        private const float WallReach = 7f;        // m
        private const int WallLooks = 6;           // random ways it looks for one
        private const float HighEnough = 4f;       // m off the ground, under open sky: it only falls down or level from here
        private const float SkyCheck = 12f;        // m: no ceiling this close = open sky
        private const float LeastLift = 0.5f;      // the first way is at least this much upward: off the ground at once

        private const float LashSnap = 0.5f;       // of Havoc Snap: the jerk of each lash after the first

        private const float SpareAfter = 3f;       // s: the drop after it counts too

        private static readonly List<Elements> HavocNear = new();

        private Lighter _havocBy;
        private float _havocUntil, _turnAt;   // server, Time.time
        private float _sparedUntil = float.NegativeInfinity;   // server, Time.time
        private float _jerkedAt = float.NegativeInfinity;   // server, Time.fixedTime
        private Vector3 _fallWay, _expected;  // server: which way is down now, and how fast it should be going if it hit nothing
        private bool _fallsFree;              // server: Expected is known
        private float _lastCrash, _lastCrashDamage;

        /// <summary>Every machine: its gravity has gone wild.</summary>
        public bool IsInHavoc => Has(State.Havoc);

        /// <summary>SERVER: thrown by their own core (or just now dropped by it): the crashes hurt, but don't kill them outright.</summary>
        public bool IsSparedByHavoc => Time.time < _sparedUntil;

        private bool HavocOn => Time.time < _havocUntil;

        /// <summary>SERVER: its gravity goes wild, for this long (s). Again while it's on: for the longer of the two.</summary>
        public bool ServerHavoc(float seconds, in Lighter by)
        {
            if (!RequireServer() || !enabled || IsInside || _blown) return false;
            _havocBy = by;
            bool fresh = !HavocOn;
            _havocUntil = Mathf.Max(_havocUntil, Time.time + seconds);
            _sparedUntil = by.Root == transform ? Time.time + seconds + SpareAfter : float.NegativeInfinity;
            if (!fresh) return true;

            _fallsFree = false;
            _jerkedAt = Time.fixedTime;
            TurnGravity(first: true);
            if (!_body.TooBigToThrow)
            {
                _body.ServerStun(settings.havocStunAfter);
                _body.ServerPush(_fallWay * settings.havocSnap, Center, ForceMode.VelocityChange, knockDown: true);
            }
            Sync();
            return true;
        }

        /// <summary>
        /// SERVER: one lash from a core: thrown another way at once, and it falls that way until the next, or for this long (s).
        /// </summary>
        /// <param name="way">Which way it went.</param>
        /// <param name="keepsTurning">With no more lashes, it goes on turning by itself until then.</param>
        public bool ServerLash(float holds, in Lighter by, out Vector3 way, bool keepsTurning = false)
        {
            bool fresh = !HavocOn;
            way = Vector3.zero;
            if (!ServerHavoc(holds, by)) return false;
            if (!fresh)
            {
                TurnGravity(first: false);
                _jerkedAt = Time.fixedTime;
                if (!_body.TooBigToThrow) _body.ServerPush(_fallWay * (settings.havocSnap * LashSnap), Center, ForceMode.VelocityChange);
            }
            _havocBy = by;
            _havocUntil = Time.time + holds;
            _turnAt = keepsTurning ? Time.time + settings.havocTurn.y : float.PositiveInfinity;   // infinity: only lashes turn it
            way = _fallWay;
            return true;
        }

        /// <summary>SERVER: ordinary gravity again, now.</summary>
        public void ServerCalm()
        {
            if (RequireServer()) _havocUntil = 0f;
        }

        /// <summary>SERVER, every physics step.</summary>
        private void TickHavoc()
        {
            if (!HavocOn) return;
            if (IsInside)
            {
                _havocUntil = 0f;
                return;
            }
            if (Time.time >= _turnAt)
            {
                TurnGravity(first: false);
                TurnClientsRpc(_fallWay);
            }
            if (_body.TooBigToThrow)
            {
                if (FieldClaims.Claim(_body)) _body.ServerPush(_fallWay * settings.havocShove, Center, ForceMode.Acceleration);
                return;
            }

            _body.ServerStun(settings.havocStunAfter);
            Vector3 velocity = _body.Velocity;
            bool jerked = Time.fixedTime - _jerkedAt < Time.fixedDeltaTime * 1.5f;   // that change of speed was ours
            if (_fallsFree && !jerked) Crash((velocity - _expected).magnitude);
            _fallsFree = FieldClaims.Claim(_body);
            if (!_fallsFree) return;

            // Falls that way, up to Havoc Speed (something already faster isn't braked).
            float dt = Time.fixedDeltaTime;
            Vector3 next = Vector3.ClampMagnitude(velocity + _fallWay * (settings.havocPull * dt),
                                                  Mathf.Max(settings.havocSpeed, velocity.magnitude));
            _expected = next;
            _body.ServerPush((next - velocity) / dt - Physics.gravity, Center, ForceMode.Acceleration);
        }

        /// <summary>It lost this much speed at once (m/s): it hit something.</summary>
        private void Crash(float lost)
        {
            if (_body.HurtsItselfCrashing || lost <= settings.crashStart) return;
            float damage = (lost - settings.crashStart) * settings.crashDamage;
            _lastCrash = lost;
            _lastCrashDamage = damage;
            Hurt(damage, Center, _havocBy);
        }

        private void TurnGravity(bool first)
        {
            _turnAt = Time.time + Random.Range(settings.havocTurn.x, settings.havocTurn.y);
            if (_body.TooBigToThrow)
            {
                // Mostly sideways, the other side each time, with a twist: it skids instead of only speeding up or braking.
                Vector3 side = Vector3.ProjectOnPlane(transform.right, Vector3.up).normalized;
                if (Vector3.Dot(_fallWay, side) > 0f) side = -side;
                Vector3 along = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
                _fallWay = (side + along * Random.Range(-0.5f, 0.5f)).normalized;
                _body.ServerSpin(Vector3.up * Random.Range(-settings.havocTwist, settings.havocTwist));
                return;
            }

            Vector3 before = _fallWay;
            float luck = Random.value;
            if (first || !((luck < TowardBody && WayToBody(out _fallWay)) || (luck < TowardBody + TowardWall && WayToWall(out _fallWay))))
            {
                _fallWay = Random.onUnitSphere;
                for (int i = 0; i < 8 && !first && Vector3.Angle(_fallWay, before) < SharpTurn; i++) _fallWay = Random.onUnitSphere;
            }
            if (first) _fallWay = new Vector3(_fallWay.x, Mathf.Max(Mathf.Abs(_fallWay.y), LeastLift), _fallWay.z).normalized;
            else if (_fallWay.y > 0f && !Solid(Vector3.down, HighEnough, out _) && !Solid(Vector3.up, SkyCheck, out _))
                _fallWay.y = -_fallWay.y;   // high up in the open: don't let it sail away
            _body.ServerSpin(Random.onUnitSphere * settings.havocSpin);
        }

        /// <summary>At something near it, any body it could hit.</summary>
        private bool WayToBody(out Vector3 way)
        {
            way = _fallWay;
            Near(Center, settings.havocReach, HavocNear);
            HavocNear.Remove(this);
            if (HavocNear.Count == 0) return false;
            Vector3 to = HavocNear[Random.Range(0, HavocNear.Count)].Center - Center;
            if (to.sqrMagnitude < 0.25f) return false;   // on it already
            way = to.normalized;
            return true;
        }

        /// <summary>At the nearest wall, ceiling or ground it finds looking a few random ways.</summary>
        private bool WayToWall(out Vector3 way)
        {
            way = _fallWay;
            float nearest = float.MaxValue;
            for (int i = 0; i < WallLooks; i++)
            {
                Vector3 look = Random.onUnitSphere;
                if (!Solid(look, WallReach, out float distance) || distance >= nearest || distance < 1f) continue;   // against it already
                nearest = distance;
                way = look;
            }
            return nearest < float.MaxValue;
        }

        /// <summary>The ground, a wall or a ceiling this way. Bodies don't count.</summary>
        private bool Solid(Vector3 way, float reach, out float distance)
        {
            distance = float.MaxValue;
            int count;
            while ((count = Physics.RaycastNonAlloc(Center, way, _between, reach, ~0, QueryTriggerInteraction.Ignore)) == _between.Length)
                _between = new RaycastHit[_between.Length * 2];
            for (int i = 0; i < count; i++)
                if (_between[i].distance < distance && WorldBodies.Of(_between[i].collider) == null) distance = _between[i].distance;
            return distance < float.MaxValue;
        }

        // ============================================================
        // LOOKS (every machine)
        // ============================================================

        private const float TurnCrack = 1.6f, TurnWidth = 0.11f, TurnTime = 0.2f;   // m, m, s
        private float _darkDue;

        /// <summary>It was thrown another way with no core to be seen: dark lightning cracks into it from behind.</summary>
        [Rpc(SendTo.ClientsAndHost)]
        private void TurnClientsRpc(Vector3 way)
        {
            if (!enabled || settings.havocArc == null) return;   // OnValidate says so
            Vector3 to = Surface(Center - way * TurnCrack * 2f);
            ArcBolt.Play(settings.havocArc, to + (Random.insideUnitSphere * 0.6f - way) * TurnCrack, to, TurnWidth, TurnTime);
        }

        private void ShowHavoc() => Crawl(settings.havocArc, settings.havocCrawls, ref _darkDue);

        private void DebugHavoc(DebugSheet sheet)
        {
            if (!HavocOn && _lastCrashDamage <= 0f) return;
            sheet.Row("Havoc", (HavocOn ? $"{_havocUntil - Time.time:0.0}s left  " : "") +
                               (_lastCrashDamage > 0f ? $"last crash {_lastCrash:0.0} m/s: {_lastCrashDamage:0} dmg" : ""),
                      HavocOn ? DebugStyle.Warn : (Color?)null);
        }
    }
}
