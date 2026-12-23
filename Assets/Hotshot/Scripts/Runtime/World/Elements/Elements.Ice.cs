using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// Ice. SERVER: cold builds up in a body like heat does; at Cold To Freeze it's frozen solid for a while: stiff, sliding,
    /// helpless and brittle (IWorldBody.ServerSetFrozen, Brittle). Then it thaws, wet, and can't freeze again for a rest.
    /// Wet things freeze faster. Cold puts out fire, and heat thaws ice. A vehicle doesn't freeze solid: only its tyres ice
    /// over (IWorldBody.IcedParts). Elements.IceLooks.cs shows it.
    /// </summary>
    public sealed partial class Elements
    {
        [Tooltip("How much cold freezes it (a vehicle: ices its tyres). Higher = slower to freeze. A person is 100.")]
        [SerializeField, Min(1f)] private float coldToFreeze = 100f;

        private readonly NetworkVariable<Vector3> _wind = new();   // the way the cold blew: its icicles point along it (a direction, not a place)

        private float _frozenUntil, _warmUntil;   // server, Time.time
        private float _cold, _chilledAt;
        private bool _bodyFrozen;                 // server: what the body was last told

        /// <summary>Every machine: frozen solid (a vehicle: its tyres are iced).</summary>
        public bool IsFrozen => Has(State.Frozen);

        /// <summary>SERVER: cold now, after draining.</summary>
        public float Cold => Mathf.Max(0f, _cold - settings.coldDrain * (Time.time - _chilledAt));

        /// <summary>SERVER: how many times the damage it takes right now. Only something frozen solid is brittle.</summary>
        public float Brittle => enabled && IsIced && _body.IcedParts == null ? settings.brittle : 1f;

        private bool IsIced => Time.time < _frozenUntil;

        /// <summary>SERVER: cold is touching it. Puts out fire; enough of it, and it freezes.</summary>
        /// <param name="wind">The way it blows (world). Zero = still air.</param>
        public void ServerChill(float amount, Vector3 wind)
        {
            if (!RequireServer() || !enabled || IsInside || IsIced) return;
            PutOut();
            if (Time.time < _warmUntil) return;
            _cold = Cold + amount * (Time.time < _wetUntil ? settings.wetCold : 1f);
            _chilledAt = Time.time;
            if (_cold >= coldToFreeze) ServerFreeze(wind);
        }

        /// <summary>SERVER: frozen now. False if it can't be: frozen already, thawed a moment ago, or inside a vehicle.</summary>
        /// <param name="wind">The way the cold blew (world): its icicles point along it. Zero = still air, they hang.</param>
        public bool ServerFreeze(Vector3 wind)
        {
            if (!RequireServer() || !enabled || IsInside || IsIced || Time.time < _warmUntil) return false;
            PutOut();
            _cold = 0f;
            _wind.Value = wind.normalized;
            _wetUntil = 0f;   // it's ice now
            _frozenUntil = Time.time + settings.freezeTime;
            _warmUntil = _frozenUntil + settings.freezeRest;
            Sync();
            return true;
        }

        /// <summary>SERVER: a hit killed it while it was frozen: it bursts into shards (looks only) and it's loose again.</summary>
        public void ServerShatter()
        {
            if (!RequireServer() || !IsIced) return;
            _frozenUntil = 0f;
            ShatterClientsRpc(Center);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void ShatterClientsRpc(NetPosition at)
        {
            if (enabled) FxPool.Play(settings.shatter, at, Quaternion.identity, life: ZapLife);
        }

        /// <summary>SERVER, every physics step: tell the body when it freezes and thaws (it changes its physics, so only here).</summary>
        private void FreezeAndThaw()
        {
            if (IsIced && IsInside) _frozenUntil = 0f;
            if (IsIced == _bodyFrozen) return;
            _bodyFrozen = IsIced;
            _body.ServerSetFrozen(_bodyFrozen);
            if (_bodyFrozen) return;
            _warmUntil = Time.time + settings.freezeRest;
            ServerWet(settings.wetTime);
        }
    }
}
