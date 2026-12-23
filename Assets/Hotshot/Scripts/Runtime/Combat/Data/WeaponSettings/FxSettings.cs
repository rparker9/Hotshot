using System;
using UnityEngine;

namespace Hotshot.Combat
{
    /// <summary>A gun's effects (WeaponDefinition.fx; CharacterWeaponFx, the shot types and ProjectileSystem, every machine,
    /// cosmetic and local only). Played from the FX pool.</summary>
    [Serializable]
    public sealed class FxSettings
    {
        [Tooltip("Hitscan: the streak from the muzzle to each hit. Empty = none.")]
        public Tracer tracer;
        [Tooltip("At the muzzle, once per shot. Empty = none.")]
        public GameObject muzzleFlash;
        [Tooltip("At the muzzle for as long as it charges (Firing > Charge Time): a prefab that shows the charge (a DarkCoreLook). " +
                 "Empty = none.")]
        public GameObject charge;
        [Tooltip("Where each bullet or projectile hits a surface (a body with its own Hit Fx shows that instead). " +
                 "Empty = none.")]
        public GameObject impact;
        [Tooltip("Impact plays on bodies too, alongside their own hit effect (a plasma burst on flesh). Off = a body " +
                 "shows only its own (right for bullets, whose impact is a hole in concrete).")]
        public bool impactOnBodies;
    }
}
