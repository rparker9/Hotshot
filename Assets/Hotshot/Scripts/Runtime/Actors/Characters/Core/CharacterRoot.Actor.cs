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

        /// <summary>Knocked down, getting up or dead, as this machine shows it (IsDownSynced is the server's word).</summary>
        public bool IsDown => Ragdoll != null && Ragdoll.IsDown;
        public bool IsDead => Life != null && Life.IsDead;
        public bool IsArmed => Loadout != null && Loadout.InHandWeapon != null;
    }
}
