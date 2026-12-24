using UnityEngine;

namespace Hotshot.Combat
{
    /// <summary>
    /// Marks a collider as damageable and routes hits to the Health above it.
    /// Put hitbox colliders on the Hitbox layer. Use a multiplier above 1 on the head for headshots.
    /// A character's are made at startup, one per limb, from its ragdoll (CharacterRagdoll.Hitboxes.cs).
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public sealed class Hitbox : MonoBehaviour
    {
        /// <summary>Which part of a body it is: damage, and how easily a shot there knocks someone down.</summary>
        public enum BodyPart : byte { Body, Head, Arm, Hand, Leg, Foot, Tentacle }

        [SerializeField, Min(0f)] private float damageMultiplier = 1f;
        [SerializeField] private BodyPart part = BodyPart.Body;

        public Health Owner { get; private set; }
        public int Index { get; private set; }
        public Collider Collider { get; private set; }
        public float Multiplier => damageMultiplier;
        public BodyPart Part => part;
        /// <summary>the server allows on top of its usual tolerance, for parts that don't move exactly alike on every machine.</summary>
        public float ExtraTolerance { get; set; }

        /// <summary>Set up one made in code (before its Health collects it).</summary>
        public void Configure(BodyPart bodyPart, float multiplier, float extraTolerance)
        {
            part = bodyPart;
            damageMultiplier = Mathf.Max(0f, multiplier);
            ExtraTolerance = Mathf.Max(0f, extraTolerance);
        }

        internal void Bind(Health owner, int index)
        {
            Owner = owner;
            Index = index;
            Collider = GetComponent<Collider>();
        }
    }
}
