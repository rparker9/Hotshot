using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// A shot made of pellets (rays or projectiles), spread around the aim, each doing its On Impact effects where it
    /// lands: the part HitscanShot and ProjectileShot share.
    /// </summary>
    [Serializable]
    public abstract class PelletShot : ShotType
    {
        [Tooltip("Rays or projectiles per trigger pull (shotgun > 1). The server refuses more.")]
        [Min(1)] public int pellets = 1;
        [Tooltip("Half-angle of the spread cone, aimed down sights")]
        [Unit("°")][Min(0f)] public float spreadDegrees = 0.5f;
        [Tooltip("Spread when firing from the hip, as a multiple of Spread Degrees (a shotgun may want less, a rifle more)")]
        [Min(1f)] public float hipSpreadMultiplier = 2.5f;

        [Tooltip("What each pellet does where it lands, besides its damage, in order (server): Push (shoves what it hit), " +
                 "Blast (an explosion), Spawn On Impact (leaves something behind). Add a slot, then pick from its dropdown.")]
        [SerializeReference, PickType] public List<ImpactEffect> onImpact = new() { new PushEffect() };

        /// <summary>One pellet's direction: the aim, spread inside the cone (tighter aimed down sights).</summary>
        protected Vector3 Spread(Vector3 way, bool aiming)
        {
            float spread = spreadDegrees * (aiming ? 1f : hipSpreadMultiplier);
            if (spread <= 0f) return way;
            Vector2 r = Random.insideUnitCircle * Mathf.Tan(Mathf.Min(spread, 60f) * Mathf.Deg2Rad);
            return (Quaternion.LookRotation(way) * new Vector3(r.x, r.y, 1f)).normalized;
        }

        public override void Validate(WeaponDefinition def) => ImpactEffect.ValidateAll(onImpact, def);

        /// <summary>A claim of this many pellets is allowed.</summary>
        protected bool PelletCountOk(int count) => count >= 1 && count <= pellets;
    }
}
