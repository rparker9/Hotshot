using Unity.Netcode;
using UnityEngine;
using Hotshot.Combat;
using Hotshot.World;

namespace Hotshot.Characters
{
    /// <summary>
    /// CharacterShooting as a shot type sees it (IShooter): what the form's ShotType (Combat/Shots) may ask of the
    /// character that fired it. And the form's self kick: the shooter is thrown back against the shot (OWNER, as it
    /// fires: movement is the owner's).
    /// </summary>
    public sealed partial class CharacterShooting : IShooter
    {
        Transform IShooter.Root => transform;
        Transform IShooter.Vehicle => SeatedVehicle();
        Transform IShooter.Ride
        {
            get
            {
                Transform seated = SeatedVehicle();
                CharacterMovement movement = _player.Movement;
                Rigidbody on = seated != null ? seated.GetComponentInParent<Rigidbody>()
                             : movement == null ? null : IsOwner ? movement.Platform : movement.SyncedDeck;
                return on != null ? on.transform : null;
            }
        }
        IWorldBody IShooter.Body => GetComponent<IWorldBody>();
        int IShooter.HitMask => hitMask;
        LayerMask IShooter.LineOfSightBlockers => lineOfSightBlockers;
        float IShooter.HitTolerance => hitTolerance;
        Vector3 IShooter.AimDirection => _player.Sightline.AimRotation * Vector3.forward;

        float IShooter.ServerCatchUp() => Mathf.Min(HalfRttSeconds(OwnerClientId), MaxCatchUp);

        float IShooter.CatchUpFrom(float serverCatchUp) =>
            Mathf.Min(serverCatchUp + (IsServer ? 0f : HalfRttSeconds(NetworkManager.ServerClientId)), MaxCatchUp);

        /// <summary>OWNER: the form's kick, thrown back against the shot, as it fires. Not seated, not while down.</summary>
        private void OwnerKick(Vector3 shot)
        {
            if (Weapon.selfLaunchHeight <= 0f || SeatedVehicle() != null) return;
            CharacterMovement movement = _player.Movement;
            if (movement == null || !movement.IsActive) return;
            movement.OwnerLaunch(-shot, Weapon.selfLaunchHeight);
        }
    }
}
