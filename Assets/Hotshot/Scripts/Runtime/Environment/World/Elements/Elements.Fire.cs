using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// Fire. SERVER: heat builds up in a body and drains away; at Heat To Burn it catches. It burns for a while, hurting it,
    /// heating what's near, and leaving fires on the ground it passes over. Then it can't catch again for a rest: long for
    /// something flammable (it's charred), so a pile of crates burns through once and doesn't relight itself for ever.
    /// Water and cold put it out, and wet things don't heat up. Heat thaws something frozen. Metal never burns: heat only scorches it.
    /// </summary>
    public sealed partial class Elements
    {
        private const float FireStep = 0.25f;     // s between looks around while burning
        private const float HurtStep = 0.5f;      // s between hurts
        private const float NearGround = 0.6f;    // m under it that still counts as on the ground

        /// <summary>Who started a fire: passed on as it spreads, so its damage is theirs.</summary>
        public readonly struct Lighter
        {
            public readonly ulong ClientId;
            public readonly Transform Root;

            public Lighter(ulong clientId, Transform root)
            {
                ClientId = clientId;
                Root = root;
            }
        }

        [Tooltip("Catches fire quickly, and an arc lights it at once: wood, cloth. Metal never burns, whatever this says.")]
        [SerializeField] private bool flammable = false;
        [Tooltip("How much heat sets it alight. Higher = slower to catch. A person is 100, a wooden box 30.")]
        [SerializeField, Min(1f)] private float heatToBurn = 100f;

        private static readonly List<Elements> Around = new();
        private static readonly RaycastHit[] Below = new RaycastHit[16];

        private IElementHurt _hurt;
        private Lighter _lighter;
        private float _burnUntil, _coolUntil, _fireDue, _hurtDue;   // server, Time.time
        private float _heat, _heatedAt;
        private bool _leftFire;
        private Vector3 _lastFire;

        public bool IsFlammable => flammable && !metal;
        /// <summary>Every machine.</summary>
        public bool IsBurning => Has(State.Burning);

        /// <summary>SERVER: heat now, after draining.</summary>
        public float Heat => Mathf.Max(0f, _heat - settings.heatDrain * (Time.time - _heatedAt));

        private bool IsAlight => Time.time < _burnUntil;

        /// <summary>SERVER: fire is touching it, from here. Enough heat, and it catches.</summary>
        public void ServerHeat(float amount, Vector3 from, in Lighter lighter)
        {
            if (!RequireServer() || !enabled || IsInside) return;
            _cold = 0f;
            if (IsIced)
            {
                _frozenUntil -= amount * settings.thawByHeat;
                return;
            }
            if (metal)
            {
                Hurt(amount * settings.scorch, Surface(from), lighter);
                return;
            }
            if (Time.time < _wetUntil || IsAlight || Time.time < _coolUntil) return;
            _heat = Heat + amount;
            _heatedAt = Time.time;
            if (_heat >= heatToBurn) ServerIgnite(lighter);
        }

        /// <summary>SERVER: on fire now. False if it can't be: metal, wet, frozen, burning already, or burnt out a moment ago.</summary>
        public bool ServerIgnite(in Lighter lighter)
        {
            if (!RequireServer() || !enabled || IsInside || metal) return false;
            if (Time.time < _wetUntil || IsIced || IsAlight || Time.time < _coolUntil) return false;
            _heat = 0f;
            _lighter = lighter;
            _burnUntil = Time.time + settings.burnTime;
            _coolUntil = _burnUntil + (IsFlammable ? settings.charredRest : settings.burnRest);
            _hurtDue = Time.time + HurtStep;
            _fireDue = 0f;
            _leftFire = false;
            Sync();
            return true;
        }

        /// <summary>SERVER: out at once (water, cold, getting into the truck).</summary>
        private void PutOut()
        {
            _heat = 0f;
            if (!IsAlight) return;
            _burnUntil = 0f;
            _coolUntil = Time.time + settings.burnRest;
        }

        /// <summary>SERVER: leave a fire on the ground here, on every machine. Any body can: the one that's burning, or a shooter.</summary>
        /// <param name="isTrail">This body is burning and left it behind: it doesn't heat this body. Any other fire heats everyone,
        /// whoever lit it included.</param>
        public void ServerLightGround(Vector3 at, Vector3 normal, in Lighter lighter, bool isTrail = false)
        {
            if (!RequireServer() || !enabled || WaterZone.Covers(at, 0f)) return;
            GroundFireClientsRpc(at, normal);
            GroundFire.ServerLit(settings, at, lighter, spares: isTrail ? this : null);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void GroundFireClientsRpc(NetPosition at, Vector3 normal) => GroundFire.Show(settings, at, normal);

        private void Burn()
        {
            if (!IsAlight) return;
            if (IsInside)
            {
                PutOut();
                return;
            }
            if (Time.time >= _hurtDue)
            {
                _hurtDue += HurtStep;
                Hurt(settings.burnDamage * HurtStep, Center, _lighter);
            }
            if (Time.time < _fireDue) return;
            _fireDue = Time.time + FireStep;
            Spread();
            LeaveFire();
        }

        private void Spread()
        {
            Near(Center, settings.spreadReach + BodySize, Around);
            foreach (Elements other in Around)
            {
                if (other == this) continue;
                Vector3 to = other.Surface(Center);
                Vector3 from = Surface(to);
                if ((to - from).sqrMagnitude > settings.spreadReach * settings.spreadReach || Blocked(Center, other.Center)) continue;
                other.ServerHeat(settings.spreadHeat * FireStep, from, _lighter);
            }
        }

        /// <summary>One where it caught, and another each time it has moved on, if it's on the ground.</summary>
        private void LeaveFire()
        {
            Vector3 middle = Center;
            if (_leftFire && (middle - _lastFire).sqrMagnitude < settings.groundFireGap * settings.groundFireGap) return;
            float reach = middle.y - Bottom().y + NearGround;
            int count = Physics.RaycastNonAlloc(middle, Vector3.down, Below, reach, ~0, QueryTriggerInteraction.Ignore);
            int ground = -1;
            for (int i = 0; i < count; i++)
                if (WorldBodies.Of(Below[i].collider) == null && (ground < 0 || Below[i].distance < Below[ground].distance)) ground = i;
            if (ground < 0) return;   // in the air, or on something that isn't the ground (the truck)
            _leftFire = true;
            _lastFire = middle;
            ServerLightGround(Below[ground].point, Below[ground].normal, _lighter, isTrail: true);
        }

        private void Hurt(float amount, Vector3 point, in Lighter lighter)
        {
            _hurt ??= GetComponent<IElementHurt>();
            _hurt?.ServerElementHurt(amount, point, lighter.ClientId, lighter.Root);   // a crate has no health
        }
    }
}
