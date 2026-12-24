using System;
using System.Collections.Generic;
using UnityEngine;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>
    /// Where a shot landed, for its impact effects: a hitscan pellet the server re-cast, a projectile's hit. Plain data,
    /// not the shooter: a projectile can land after whoever fired it is gone.
    /// </summary>
    public struct Impact
    {
        /// <summary>The weapon that fired it (its Damage, for effects that hurt).</summary>
        public WeaponDefinition Weapon;
        public Vector3 Point;
        public Vector3 Normal;
        /// <summary>The way the shot was going (length 1).</summary>
        public Vector3 Direction;
        /// <summary>What it hit.</summary>
        public Collider Collider;
        /// <summary>How much of its stopping power is left at this range: 1 = all (projectiles), less far off (hitscan, like damage).</summary>
        public float Falloff;
        /// <summary>What the shot could hit: area effects look for the same.</summary>
        public int Mask;
        public ulong AttackerClientId;
        /// <summary>The shooter's root, or null if they're gone.</summary>
        public Transform Attacker;
    }

    /// <summary>
    /// What a shot does where it lands, besides its built-in damage: one entry in a shot type's On Impact list
    /// (PelletShot.onImpact, picked in the Inspector): Push, Blast, Spawn On Impact, and later Ignite, Freeze, Stun...
    /// SERVER only, after the shot's damage, in list order. One instance per weapon asset, shared by every shot: keep no
    /// per-shot state in fields. A new effect is a new class; every shot type with a list gets it.
    /// </summary>
    [Serializable]
    public abstract class ImpactEffect
    {
        /// <summary>SERVER: do it, here.</summary>
        public abstract void ServerApply(in Impact impact);

        /// <summary>SERVER, before the shot's damage: it mustn't cut off the limb it hit, which this needs whole.</summary>
        public virtual bool ServerSparesLimb(in Impact impact) => false;

        /// <summary>SERVER: any effect in the list does.</summary>
        public static bool ServerSparesLimb(List<ImpactEffect> effects, in Impact impact)
        {
            if (effects == null) return false;
            for (int i = 0; i < effects.Count; i++)
                if (effects[i] != null && effects[i].ServerSparesLimb(impact)) return true;
            return false;
        }

        /// <summary>Editor: warn about missing setup (the shot type's Validate calls it).</summary>
        public virtual void Validate(WeaponDefinition def) { }

        /// <summary>SERVER: every effect in the list, in order. A hit also sets off something white-hot (Elements.Critical.cs).</summary>
        public static void ServerApplyAll(List<ImpactEffect> effects, in Impact impact)
        {
            Elements.ServerJolt(impact.Collider);
            if (effects == null) return;
            for (int i = 0; i < effects.Count; i++)
                effects[i]?.ServerApply(impact);   // an empty slot is warned about in the Editor
        }

        /// <summary>Editor: an empty slot, then each effect's own warnings.</summary>
        public static void ValidateAll(List<ImpactEffect> effects, WeaponDefinition def)
        {
            if (effects == null) return;
            for (int i = 0; i < effects.Count; i++)
            {
                if (effects[i] == null)
                    Debug.LogWarning($"[WeaponDefinition] {def.name}: On Impact slot {i} is empty. Pick an effect in its " +
                                     "dropdown or remove the slot.", def);
                else
                    effects[i].Validate(def);
            }
        }
    }
}
