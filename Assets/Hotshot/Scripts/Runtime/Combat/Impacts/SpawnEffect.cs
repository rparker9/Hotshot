using System;
using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Combat
{
    /// <summary>
    /// Leaves a networked thing where the shot lands (a gravity well): the server spawns it upright, a
    /// little off the surface.
    /// </summary>
    [Serializable]
    public sealed class SpawnEffect : ImpactEffect
    {
        [Tooltip("A networked prefab the server spawns where the shot lands (a gravity well), upright, a little " +
                 "off the surface. It must be in the NetworkManager's prefab list.")]
        public NetworkObject prefab;

        public override void ServerApply(in Impact impact)
        {
            if (prefab == null) return;   // Validate warns
            Vector3 off = impact.Point + impact.Normal * 0.1f;
            NetworkObject left = UnityEngine.Object.Instantiate(prefab, off, Quaternion.identity);
            left.Spawn(destroyWithScene: true);
        }

        public override void Validate(WeaponDefinition def)
        {
            if (prefab == null)
                Debug.LogWarning($"[WeaponDefinition] {def.name}: has a Spawn On Impact effect with no Prefab, so nothing is left behind.", def);
        }
    }
}
