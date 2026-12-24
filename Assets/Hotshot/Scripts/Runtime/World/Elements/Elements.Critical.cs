using System;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// Going critical (the Supercritical). SERVER: superheat builds up in a body, whatever it's made of, and slowly cools.
    /// Full, it explodes: a prop is gone, the living are badly hurt and catch fire on the way. White-hot (Unstable), any hit
    /// sets it off early. Heavier things take longer and blow bigger. A vehicle never explodes: it turns the heat into a
    /// burst of boost, for some damage (IWorldBody.ServerTakeOvercharge).
    /// Apart from fire's Heat (Elements.Fire.cs): metal goes critical too.
    /// The blast itself is Combat's (CriticalBlast), which World can't see: it listens to ServerWentCritical.
    /// Elements.CriticalLooks.cs shows it.
    /// </summary>
    public sealed partial class Elements
    {
        private const float ReferenceMass = 10f;   // kg: a wooden box, which takes Critical Time
        private const float IgniteAt = 0.5f;       // of the way: the living catch fire
        private const float GoneAfter = 0.5f;      // s between a prop's blast and its despawn: the message about the blast must come first
        private const float HeatSteps = 32f;       // how finely it's synced

        /// <summary>SERVER: one body going off.</summary>
        public readonly struct CriticalMass
        {
            public readonly Vector3 At;
            public readonly float Radius, Damage;
            /// <summary>Whoever heated it last.</summary>
            public readonly Lighter Lighter;

            public CriticalMass(Vector3 at, float radius, float damage, Lighter lighter)
            {
                At = at;
                Radius = radius;
                Damage = damage;
                Lighter = lighter;
            }
        }

        /// <summary>SERVER: this body went off. Whoever listens does the hurting and pushing.</summary>
        public static event Action<Elements, CriticalMass> ServerWentCritical;

        private readonly NetworkVariable<byte> _glow = new();   // 0 to HeatSteps

        private Lighter _superheater;
        private float _superheat, _superheatedAt;       // server
        private float _setOffAt, _goneAt, _settledAt;   // server, Time.time; set off: 0 = not
        /// <summary>Every machine: it exploded, and is hidden until it despawns.</summary>
        public bool IsGone => _blown;
        private bool _blown;                            // every machine: a prop that exploded, hidden until it despawns

        /// <summary>Every machine: how near it is to going critical, 0 to 1.</summary>
        public float Glow => _blown ? 0f : _glow.Value / HeatSteps;

        /// <summary>SERVER: the same, exactly, after cooling.</summary>
        public float Superheat =>
            Mathf.Clamp01(_superheat - Mathf.Max(0f, Time.time - _superheatedAt - settings.coolDelay) / settings.coolTime);

        /// <summary>Seconds of beam it takes from cold. Heavier = longer; players longer still, so they can get away.</summary>
        public float CriticalTime
        {
            get
            {
                float time = Mathf.Min(settings.criticalTime * Growth(settings.criticalGrowth), settings.criticalLongest);
                return NetworkObject != null && NetworkObject.IsPlayerObject ? time * settings.playerCritical : time;
            }
        }

        private float Growth(float power) => Mathf.Pow(Mathf.Max(0.1f, _body.Mass / ReferenceMass), power);

        /// <summary>SERVER: this many seconds of beam went into it. Ice melts first, and wet things take longer.</summary>
        public void ServerSuperheat(float seconds, in Lighter lighter)
        {
            if (!RequireServer() || !enabled || IsInside || _blown || _setOffAt > 0f || Time.time < _settledAt) return;
            _cold = 0f;
            if (IsIced)
            {
                _frozenUntil -= seconds * settings.superheatThaw;
                return;
            }
            if (Time.time < _wetUntil)
            {
                _wetUntil -= seconds * settings.boilOff;
                seconds *= settings.wetSuperheat;
            }
            _superheat = Mathf.Min(1f, Superheat + seconds / CriticalTime);
            _superheatedAt = Time.time;
            _superheater = lighter;
            if (_superheat >= IgniteAt && IsAlive) ServerIgnite(lighter);
            if (_superheat >= 1f) _setOffAt = Time.time;
        }

        /// <summary>SERVER: something hit it. White-hot, that sets it off, a moment later.</summary>
        public void ServerJolt()
        {
            if (!RequireServer() || !enabled || _blown || _setOffAt > 0f || Superheat < settings.unstable) return;
            _setOffAt = Time.time + settings.criticalFuse;
        }

        /// <summary>SERVER: something hit this collider: ServerJolt on its body, if it has one.</summary>
        public static void ServerJolt(Collider hit)
        {
            if (hit != null && WorldBodies.Of(hit) is Component body && body.TryGetComponent(out Elements elements)) elements.ServerJolt();
        }

        /// <summary>It has health, so an explosion hurts it. Anything else is destroyed by its own.</summary>
        private bool IsAlive => !metal && (_hurt ??= GetComponent<IElementHurt>()) != null;

        /// <summary>SERVER, every physics step. True: it's gone, so nothing else can happen to it.</summary>
        private bool TickCritical()
        {
            if (_blown)
            {
                if (Time.time >= _goneAt) NetworkObject.Despawn(!NetworkObject.InScenePlaced);   // from the scene: StayGone
                return true;
            }
            if (IsInside || IsIced)
            {
                _superheat = 0f;
                _setOffAt = 0f;
            }
            else if (_setOffAt > 0f && Time.time >= _setOffAt) GoCritical();
            byte glow = (byte)Mathf.CeilToInt(Superheat * HeatSteps);
            if (_glow.Value != glow) _glow.Value = glow;
            return _blown;
        }

        private void GoCritical()
        {
            _superheat = 0f;
            _setOffAt = 0f;
            _settledAt = Time.time + settings.criticalRest;
            if (_body.ServerTakeOvercharge())
            {
                Hurt(settings.overchargeDamage, Center, _superheater);
                return;
            }

            float growth = Growth(settings.blastGrowth);
            var blast = new CriticalMass(Center, settings.criticalRadius * growth, settings.criticalDamage * growth, _superheater);
            bool gone = _body is PropBody;
            if (gone)
            {
                _goneAt = Time.time + GoneAfter;
                _burnUntil = 0f;
                Sync();
            }
            CriticalClientsRpc(blast.At, blast.Radius, gone);
            if (gone) Vanish();   // before the blast: it isn't there to be pushed
            if (ServerWentCritical != null) ServerWentCritical(this, blast);
            else Debug.LogError($"[Elements] {name}: went critical, but nothing listens to ServerWentCritical, so it hurt nobody. " +
                                "Combat's CriticalBlast should.", this);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void CriticalClientsRpc(NetPosition at, float radius, bool gone)
        {
            if (gone) Vanish();
            if (enabled) ShowCriticalBlast(at, radius);
        }

        /// <summary>Hidden, and nothing can touch it, until it despawns.</summary>
        private void Vanish()
        {
            if (_blown) return;
            _blown = true;
            foreach (Renderer shown in GetComponentsInChildren<Renderer>()) shown.enabled = false;
            foreach (Collider part in GetComponentsInChildren<Collider>()) part.enabled = false;
            if (!IsServer) return;
            foreach (Rigidbody part in GetComponentsInChildren<Rigidbody>())
            {
                part.detectCollisions = false;
                part.isKinematic = true;
            }
        }

        /// <summary>
        /// Every machine, as it despawns: a prop placed in the scene is switched off, not destroyed. Netcode tells people who
        /// join later about the ones that despawned (this runs for them too), but not about destroyed ones, which they'd still see.
        /// </summary>
        private void StayGone()
        {
            if (_body is PropBody && NetworkObject.InScenePlaced && NetworkManager != null && !NetworkManager.ShutdownInProgress)
                gameObject.SetActive(false);
        }

        /// <summary>SERVER, for the console: this hot now, 0 to 1. False if it can't be.</summary>
        public bool ServerSetSuperheat(float share, in Lighter lighter)
        {
            if (!RequireServer() || !enabled || IsInside || IsIced || _blown || Time.time < _settledAt) return false;
            _superheat = Mathf.Clamp01(share);
            _superheatedAt = Time.time;
            _superheater = lighter;
            if (_superheat >= 1f) _setOffAt = Time.time;
            return true;
        }
    }
}
