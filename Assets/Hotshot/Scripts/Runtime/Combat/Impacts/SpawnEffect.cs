using System;
using Unity.Netcode;
using UnityEngine;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>
    /// Leaves a networked thing where the shot lands (a gravity well, a zero-g field): the server spawns it upright, a
    /// little off the surface.
    /// </summary>
    [Serializable]
    public sealed class SpawnEffect : ImpactEffect
    {
        [Tooltip("A networked prefab the server spawns where the shot lands (a gravity well, a field), upright, a little " +
                 "off the surface. It must be in the NetworkManager's prefab list.")]
        public NetworkObject prefab;
        [Tooltip("It stands on the ground below where it lands (up to 10 m down), not on a wall, a vehicle or a claimant " +
                 "it hit. For things that rise from the ground (a zero-g field).")]
        public bool onGround;

        private static readonly RaycastHit[] _below = new RaycastHit[16];

        public override void ServerApply(in Impact impact)
        {
            if (prefab == null) return;   // Validate warns
            Vector3 off = impact.Point + impact.Normal * 0.1f;
            NetworkObject left = UnityEngine.Object.Instantiate(prefab, onGround ? GroundBelow(off) : off, Quaternion.identity);
            left.Spawn(destroyWithScene: true);
        }

        public override void Validate(WeaponDefinition def)
        {
            if (prefab == null)
                Debug.LogWarning($"[WeaponDefinition] {def.name}: has a Spawn On Impact effect with no Prefab, so nothing is left behind.", def);
        }

        /// <summary>The first ground straight below (not a body: a prop, the vehicle, a character), or the point itself.</summary>
        private static Vector3 GroundBelow(Vector3 from)
        {
            const float Reach = 10f;   // m
            int count = Physics.RaycastNonAlloc(from, Vector3.down, _below, Reach, ~0, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            Vector3 ground = from;
            for (int i = 0; i < count; i++)
            {
                RaycastHit below = _below[i];
                if (below.distance >= nearest || WorldBodies.Of(below.collider) != null) continue;
                nearest = below.distance;
                ground = below.point;
            }
            return ground;
        }
    }
}
