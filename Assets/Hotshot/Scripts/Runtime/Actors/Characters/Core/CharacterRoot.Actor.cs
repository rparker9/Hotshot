using UnityEngine;
using Hotshot.Actors;

namespace Hotshot.Characters
{
    /// <summary>The character as any AI sees it (IActor).</summary>
    public sealed partial class CharacterRoot : IActor
    {
        private const float ChestBelowEyes = 0.3f;     // m
        private const float ChestAboveFeet = 1.4f;     // m: no eyes to go by

        public ActorKind Kind => IsPlayerControlled ? ActorKind.Player : ActorKind.Npc;
        public Transform Root => transform;
        public Vector3 Position => transform.position;

        /// <summary>Their upper chest.</summary>
        public Vector3 AimPoint => Sightline != null && Sightline.IsReady
            ? Sightline.EyePosition + Vector3.down * ChestBelowEyes
            : transform.position + Vector3.up * ChestAboveFeet;

        /// <summary>From its ragdoll's phase (getting up is still Down), as this machine shows it. IsDownSynced is the server's word.</summary>
        public ActorState State => Life != null && Life.IsDead ? ActorState.Dead
                                 : Ragdoll != null && Ragdoll.IsDown ? ActorState.Down
                                 : ActorState.Up;
        public bool IsArmed => Loadout != null && Loadout.InHandWeapon != null;
    }
}
