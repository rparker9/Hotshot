using System;
using UnityEngine;

namespace Hotshot.Combat
{
    /// <summary>The shot turns into a spear that drags off what it hit and pins it to what's behind (LonginusSpear: the Longinus).</summary>
    [Serializable]
    public sealed class SkewerEffect : ImpactEffect
    {
        [Tooltip("The spear the server spawns (Prefabs/LonginusSpear): how far it carries and how long it holds are on it. It must be " +
                 "in the NetworkManager's prefab list.")]
        public LonginusSpear spear;

        public override void ServerApply(in Impact impact)
        {
            if (spear == null)
            {
                Debug.LogError($"[SkewerEffect] {impact.Weapon.name}: no Spear, so it held nothing. Assign Prefabs/LonginusSpear in its On Impact.",
                               impact.Weapon);
                return;
            }
            LonginusSpear thrown = UnityEngine.Object.Instantiate(spear, impact.Point, Quaternion.LookRotation(impact.Direction));
            thrown.ServerHit(impact);
            thrown.NetworkObject.Spawn(destroyWithScene: true);
        }

        public override bool ServerSparesLimb(in Impact impact) =>
            LonginusSpear.FindNail(impact.Collider, impact.Point, impact.Direction, impact.Mask, impact.Attacker, out _);

        public override void Validate(WeaponDefinition def)
        {
            if (spear == null)
                Debug.LogWarning($"[WeaponDefinition] {def.name}: has a Skewer effect with no Spear, so it holds nothing. Assign Prefabs/LonginusSpear.", def);
        }
    }
}
