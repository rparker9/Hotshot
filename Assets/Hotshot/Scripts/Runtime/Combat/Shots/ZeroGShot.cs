using System;
using UnityEngine;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>
    /// A zero-g orb (ZeroGOrb) that drifts off the way the shooter aims, swallowing and carrying what it touches. The server spawns
    /// it, and everyone sees that one, the shooter too: it leaves the gun a round trip after they fire. Its size, speed and time are
    /// on the orb's prefab.
    /// </summary>
    [Serializable]
    public sealed class ZeroGShot : ShotType
    {
        private const float Ahead = 0.8f;   // m in front of the eye

        [Tooltip("The orb the server spawns (Prefabs/ZeroGOrb). It must be in the NetworkManager's prefab list.")]
        public ZeroGOrb orb;

        public override ShotPayload OwnerFire(WeaponDefinition def, IShooter shooter, Vector3 origin, Vector3 way) =>
            new() { Origin = origin, Way = way };

        public override bool ServerCheck(WeaponDefinition def, ref ShotPayload shot) => IsDirection(shot.Way);

        public override void ServerFire(WeaponDefinition def, IShooter shooter, ref ShotPayload shot)
        {
            if (orb == null)
            {
                Debug.LogError($"[ZeroGShot] {def.name}: no Orb, so it fired nothing. Assign Prefabs/ZeroGOrb in its Shot.", def);
                return;
            }
            Vector3 way = shot.Way.normalized, at = shot.Origin + way * Ahead;
            ZeroGOrb fired = UnityEngine.Object.Instantiate(orb, Elements.Blocked(shot.Origin, at) ? shot.Origin : at, Quaternion.identity);
            fired.ServerDrift(way, shooter.Vehicle != null ? shooter.Vehicle : shooter.Root);   // seated, the vehicle is what it would catch
            fired.NetworkObject.Spawn(destroyWithScene: true);
        }

        public override void Present(WeaponDefinition def, IShooter shooter, in ShotPayload shot) { }   // the orb shows itself

        public override void Validate(WeaponDefinition def)
        {
            if (orb == null)
                Debug.LogWarning($"[WeaponDefinition] {def.name}: its Zero-G shot has no Orb, so it fires nothing. Assign Prefabs/ZeroGOrb.", def);
        }
    }
}
