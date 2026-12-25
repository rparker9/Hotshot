using UnityEngine;

namespace Hotshot.Actors
{
    /// <summary>What sort of actor it is.</summary>
    public enum ActorKind { Player, Npc, Claimant }

    /// <summary>
    /// The same three for every actor, whatever its body does about them.
    /// Up: in control of itself. Down: it can't do anything (knocked down, getting up, stunned, frozen, dragged off), but it will
    /// again. Dead. Each body has one place that switches: CharacterRagdoll.Phases.cs, ClaimantMass.State.cs.
    /// </summary>
    public enum ActorState : byte { Up, Down, Dead }

    /// <summary>
    /// Anything alive: a player, an NPC, a claimant. What any AI can tell about one by looking, whatever body it has, so
    /// AI doesn't ask "is it a claimant? is it a person?". CharacterRoot and ClaimantMotor are the two there are now.
    /// Every one that's spawned is in ActorRegistry.
    ///
    /// Only for what's true of all of them. What only one body has (a seat, tentacles) stays with that body; pushing,
    /// stunning and freezing is IWorldBody; being eaten is Organic.
    ///
    /// Keeping one? Before using it again, check IsSpawned as well as null: C#'s null check on an interface doesn't
    /// notice that Unity has destroyed it.
    /// </summary>
    public interface IActor
    {
        ActorKind Kind { get; }

        /// <summary>It's in the game. False once it has despawned. Every machine.</summary>
        bool IsSpawned { get; }

        /// <summary>The top of it: its colliders are under here, except a ragdoll's physics bones.</summary>
        Transform Root { get; }

        /// <summary>Where it is (world): a character's feet, a claimant's knot. Every machine.</summary>
        Vector3 Position { get; }

        /// <summary>Where to aim to hit it (world): a character's upper chest, a claimant's knot. Every machine.</summary>
        Vector3 AimPoint { get; }

        /// <summary>Up, Down or Dead (a player can still respawn). Every machine.</summary>
        ActorState State { get; }

        /// <summary>It can't do anything right now: down, or dead.</summary>
        bool IsDown => State != ActorState.Up;

        bool IsDead => State == ActorState.Dead;

        /// <summary>It has a gun in its hands. Every machine.</summary>
        bool IsArmed { get; }
    }
}
