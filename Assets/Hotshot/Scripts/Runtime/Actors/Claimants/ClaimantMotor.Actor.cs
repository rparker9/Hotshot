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
        /// <summary>Its body keeps it (ClaimantMass.State.cs).</summary>
        public ActorState State => _mass.State;
        /// <summary>Never: a gun, that is.</summary>
        public bool IsArmed => false;
    }
}
