using System;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>A shot's cone of force (HitscanShot, WaveShot; applied by ForceCone on the server).</summary>
    [Serializable]
    public sealed class ForceConeSettings
    {
        /// <summary>The cone's speeds are written for something this heavy (kg): a person.</summary>
        public const float PersonMass = 70f;

        [Tooltip("How far each shot's cone of force reaches (m). Everything in it is shoved away, hit by a pellet or not: " +
                 "characters (teammates too) stagger or go down, props, claimants and the vehicle are pushed for their mass. " +
                 "Hardest point-blank, nothing at the far end; walls shield. A Wave form's cone also does its Damage, " +
                 "falling off the same way (no hitbox multipliers, no friendly fire). 0 = no cone.")]
        [Unit("m")][Min(0f)] public float length = 0f;
        [Tooltip("How wide the cone is, side to side, edge to edge (°).")]
        [Unit("°")][Range(1f, 120f)] public float angle = 30f;
        [Tooltip("How tall the cone is, next to its width: 1 = round, 0.4 = 2.5 times as wide as it's tall.")]
        [Range(0.1f, 1f)] public float aspect = 1f;
        [Tooltip("How fast a person (70 kg) point-blank is shoved away (m/s). Over Knock Over Speed (4) they go down; " +
                 "a crate flies faster, up to Max Speed; the vehicle barely moves.")]
        [Unit("m/s")][Min(0f)] public float speed = 7f;
        [Tooltip("Extra upward speed for a person point-blank (m/s), so the shoved come off their feet.")]
        [Unit("m/s")][Min(0f)] public float lift = 1.5f;
        [Tooltip("Every character in the cone goes down (teammates too), wherever it catches them, thrown as hard as " +
                 "Speed says: point-blank they fly, at the far end they just crumple. No flinch or stagger. Off = the cone " +
                 "shoves them like bullets do (flinch, stagger, down past Knock Over Speed).")]
        public bool knocksDown;
        [Tooltip("The fastest the cone throws anything (m/s), however light. Lower = crates fly less far.")]
        [Unit("m/s")][Min(0f)] public float maxSpeed = 20f;

        /// <summary>The push (N·s) the cone gives something of this mass. Away: length 1. Scale: 1 point-blank, 0 at the end.</summary>
        public Vector3 Impulse(Vector3 away, float scale, float mass) =>
            Vector3.ClampMagnitude((away * speed + Vector3.up * lift) * (scale * PersonMass), maxSpeed * mass);
    }
}
