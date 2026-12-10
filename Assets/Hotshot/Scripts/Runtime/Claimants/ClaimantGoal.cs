using System;
using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Claimants
{
    public enum GoalKind { Beside, Aboard, Prey, Den }

    /// <summary>
    /// Where it wants to be. The mind only ever says this: the motor works out what that takes from where it is now.
    /// Wanting to be aboard while it's on the ground makes it leap, and wanting to be anywhere else while it's
    /// holding on makes it jump off.
    /// </summary>
    public struct ClaimantGoal : INetworkSerializable, IEquatable<ClaimantGoal>
    {
        public GoalKind Kind;
        public Vector3 Place;   // Beside and Aboard: in the vehicle's space

        /// <summary>On the ground, keeping to this place by the vehicle.</summary>
        public static ClaimantGoal Beside(Vector3 place) => new() { Kind = GoalKind.Beside, Place = place };
        /// <summary>On the vehicle, here.</summary>
        public static ClaimantGoal Aboard(Vector3 place) => new() { Kind = GoalKind.Aboard, Place = place };
        /// <summary>Right up to the person it's after (ClaimantMotor.Prey).</summary>
        public static ClaimantGoal Prey => new() { Kind = GoalKind.Prey };
        /// <summary>Home.</summary>
        public static ClaimantGoal Den => new() { Kind = GoalKind.Den };

        /// <summary>In steps of 5 cm, so a hair's difference in the maths isn't sent as a change.</summary>
        public ClaimantGoal Rounded()
        {
            Vector3 steps = Place * 20f;
            return new ClaimantGoal
            {
                Kind = Kind,
                Place = new Vector3(Mathf.Round(steps.x), Mathf.Round(steps.y), Mathf.Round(steps.z)) / 20f,
            };
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Kind);
            serializer.SerializeValue(ref Place);
        }

        public bool Equals(ClaimantGoal other) => Kind == other.Kind && Place == other.Place;
        public override bool Equals(object obj) => obj is ClaimantGoal other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Kind, Place);
    }

    /// <summary>How it got into the air. There's one way of being in the air; this is what makes each time different.</summary>
    public struct ClaimantFlight : INetworkSerializable, IEquatable<ClaimantFlight>
    {
        public Vector3 Push;     // m/s, on top of the vehicle's own speed
        public bool Aimed;       // leaping at the vehicle: it goes with it, and lands on it
        public bool Tumbling;    // out of control: it bounces and rolls before it's back on its hands

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Push);
            serializer.SerializeValue(ref Aimed);
            serializer.SerializeValue(ref Tumbling);
        }

        public bool Equals(ClaimantFlight other) =>
            Push == other.Push && Aimed == other.Aimed && Tumbling == other.Tumbling;
        public override bool Equals(object obj) => obj is ClaimantFlight other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Push, Aimed, Tumbling);
    }
}
