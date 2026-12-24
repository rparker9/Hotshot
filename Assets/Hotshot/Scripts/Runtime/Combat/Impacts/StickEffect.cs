using System;
using UnityEngine;

namespace Hotshot.Combat
{
    /// <summary>Leaves a charge stuck to whatever the shot hit, which explodes a little later (StickyCharge: the Pressure Cooker).</summary>
    [Serializable]
    public sealed class StickEffect : ImpactEffect
    {
        [Tooltip("The charge the server spawns (Prefabs/StickyCharge): its fuse, damage and blast are on it. It must be in the " +
                 "NetworkManager's prefab list.")]
        public StickyCharge charge;

        public override void ServerApply(in Impact impact)
        {
            if (charge == null)
            {
                Debug.LogError($"[StickEffect] {impact.Weapon.name}: no Charge, so nothing stuck. Assign Prefabs/StickyCharge in its On Impact.",
                               impact.Weapon);
                return;
            }
            StickyCharge stuck = UnityEngine.Object.Instantiate(charge, impact.Point, Quaternion.identity);
            stuck.ServerStick(impact.Collider, impact.Point, impact.Normal, impact.AttackerClientId, impact.Attacker);
            stuck.NetworkObject.Spawn(destroyWithScene: true);
        }

        public override void Validate(WeaponDefinition def)
        {
            if (charge == null)
                Debug.LogWarning($"[WeaponDefinition] {def.name}: has a Stick effect with no Charge, so nothing sticks. Assign Prefabs/StickyCharge.", def);
        }
    }
}
