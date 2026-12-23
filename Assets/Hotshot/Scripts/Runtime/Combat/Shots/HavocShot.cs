using System;
using UnityEngine;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>
    /// A berserk core (HavocCore) that flies straight ahead from the gun and leaves havoc in its wake, as strong as the shot was
    /// charged. Held too long, it breaks loose in the shooter's hands instead and thrashes about, with them in the middle.
    /// The server spawns the core, and everyone sees that one, the shooter too: it leaves the gun a round trip after they let go.
    /// How far it goes, its reach and its wake are on the core's prefab.
    /// </summary>
    [Serializable]
    public sealed class HavocShot : ShotType
    {
        private const float InHands = 0.4f;   // m in front of the eye: about its radius

        [Tooltip("The core the server spawns (Prefabs/HavocCore). It must be in the NetworkManager's prefab list.")]
        public HavocCore core;

        public override bool CanOverload => true;

        public override ShotPayload OwnerFire(WeaponDefinition def, IShooter shooter, Vector3 origin, Vector3 way) =>
            new() { Origin = origin, Way = way };

        public override bool ServerCheck(WeaponDefinition def, ref ShotPayload shot) => IsDirection(shot.Way);

        public override void ServerFire(WeaponDefinition def, IShooter shooter, ref ShotPayload shot)
        {
            HavocCore flying = Make(def, shot.Origin);
            if (flying == null) return;
            flying.ServerFly(By(shooter), shot.Charge, shot.Way.normalized, shooter.MuzzlePosition);
            flying.NetworkObject.Spawn(destroyWithScene: true);
        }

        public override void ServerOverload(WeaponDefinition def, IShooter shooter, in ShotPayload shot)
        {
            Vector3 way = IsDirection(shot.Way) ? shot.Way.normalized : shooter.AimDirection;
            Vector3 eye = shooter.EyePosition, at = eye + way * InHands;
            HavocCore loose = Make(def, Elements.Blocked(eye, at) ? eye : at);
            if (loose == null) return;
            loose.ServerThrash(By(shooter), shot.Charge, way, shooter.Root.GetComponent<Elements>());
            loose.NetworkObject.Spawn(destroyWithScene: true);
        }

        public override void Present(WeaponDefinition def, IShooter shooter, in ShotPayload shot) { }   // the core shows itself

        public override void Validate(WeaponDefinition def)
        {
            if (core == null)
                Debug.LogWarning($"[WeaponDefinition] {def.name}: its Havoc shot has no Core, so it fires nothing. Assign Prefabs/HavocCore.", def);
        }

        private HavocCore Make(WeaponDefinition def, Vector3 at)
        {
            if (core != null) return UnityEngine.Object.Instantiate(core, at, Quaternion.identity);
            Debug.LogError($"[HavocShot] {def.name}: no Core, so it fired nothing. Assign Prefabs/HavocCore in its Shot.", def);
            return null;
        }

        private static Elements.Lighter By(IShooter shooter) => new(shooter.OwnerClientId, shooter.Root);
    }
}
