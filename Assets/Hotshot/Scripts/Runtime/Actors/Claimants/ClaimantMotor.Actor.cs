using UnityEngine;
using Hotshot.Actors;

namespace Hotshot.Claimants
{
    /// <summary>The claimant as any AI sees it (IActor).</summary>
    public sealed partial class ClaimantMotor : IActor
    {
        public ActorKind Kind => ActorKind.Claimant;
        public Transform Root => transform;
        public Vector3 Position => transform.position;
        /// <summary>Its knot.</summary>
        public Vector3 AimPoint => transform.position;
        /// <summary>Stunned, frozen or dead. Being dragged off by a spear isn't in here yet: only the server knows.</summary>
        public bool IsDown => IsDead || _mass.IsStunned;
        public bool IsDead => Situation == ClaimantSituation.Dead;
        /// <summary>Never: a gun, that is.</summary>
        public bool IsArmed => false;
    }
}
