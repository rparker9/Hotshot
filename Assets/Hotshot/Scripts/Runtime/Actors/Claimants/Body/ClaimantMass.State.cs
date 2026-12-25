using Unity.Netcode;
using UnityEngine;
using Hotshot.Actors;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Whether it's Up, Down or Dead, and the only place that switches between them. The same three as every actor
    /// (ActorState); a claimant has no getting up: its tentacles just take hold again.
    ///
    ///   Up ⇄ Down ──▶ Dead (for good)
    ///
    /// Down is for as long as anything keeps it down (KeptDown): stunned, frozen, or dragged off by a spear. The body lets go
    /// of everything and hangs limp (HangLimp), and the mind does nothing (ClaimantMind.KnockedOut).
    /// To add another way of going down, add it to KeptDown and call UpdateState when it starts.
    ///
    /// The server decides; the others read it. Everything else asks IsDown or IsDead, never why.
    /// </summary>
    public sealed partial class ClaimantMass
    {
        private readonly NetworkVariable<ActorState> _netState = new(ActorState.Up);

        /// <summary>Up, Down or Dead. Every machine.</summary>
        public ActorState State => _netState.Value;
        /// <summary>No control of itself: down, or dead. Every machine.</summary>
        public bool IsDown => State != ActorState.Up;
        /// <summary>Every machine.</summary>
        public bool IsDead => State == ActorState.Dead;

        /// <summary>SERVER: something is keeping it down.</summary>
        private bool KeptDown => _stun.IsOn || _frozen || IsDragged;

        /// <summary>SERVER: every physics step, and at once when something that keeps it down starts.</summary>
        private void UpdateState()
        {
            if (IsDead) return;
            ActorState now = KeptDown ? ActorState.Down : ActorState.Up;
            if (now != State) _netState.Value = now;
        }

        /// <summary>SERVER: dead. Every tentacle lets go, for good, and the body drags to a stop.</summary>
        public void ServerDie()
        {
            if (!RequireServer() || IsDead) return;
            _netState.Value = ActorState.Dead;
            for (int i = 0; i < _nails.Length; i++) Unnail(i);
            foreach (ClaimantTentacle tentacle in _tentacles) tentacle.LetGo(float.MaxValue);
            _ice.Thaw();   // or thawing later would put back the grip it had alive

            // Alive it glides (low friction suits the rope pulls); dead it's a heavy lump that skids to a stop.
            _shape.sharedMaterial = new PhysicsMaterial("Claimant (dead)")
            {
                dynamicFriction = 1f,
                staticFriction = 1f,
                bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Maximum,
                bounceCombine = PhysicsMaterialCombine.Minimum,
            };
            _rb.linearDamping = 0.5f;
        }
    }
}
