using Unity.Netcode;
using UnityEngine;
using UnityEngine.Animations.Rigging;

namespace Hotshot.Player
{
    /// <summary>
    /// EVERY BODY, presentation: turns the head (Multi-Aim rig) toward where the body is looking. Uses
    /// PlayerSightline's aim, the same one the gun follows: exact for you, smoothed synced aim for others.
    /// Driving, it fades out and leaves the head to the driving animation (eyes on the road). On foot and as a
    /// passenger the head follows the aim.
    /// </summary>
    [RequireComponent(typeof(PlayerSightline))]
    public sealed class PlayerHeadAim : NetworkBehaviour
    {
        [Header("Rig")]
        [Tooltip("Rig containing a Multi-Aim constraint on the head/neck that targets Head Aim Target")]
        [SerializeField] private Rig lookRig;

        [Header("Targets")]
        [SerializeField] private Transform viewPosition;
        [SerializeField] private Transform headAimTarget;

        [Header("Settings")]
        [SerializeField] private float aimDistance = 10f;

        [Tooltip("How fast head aim fades in/out when taking or leaving the driver's seat (per second)")]
        [SerializeField] private float blendSpeed = 4f;

        private PlayerSightline _sightline;
        private PlayerRiding _riding;

        private void Awake()
        {
            _sightline = GetComponent<PlayerSightline>();
            _riding = GetComponent<PlayerRiding>();
            if (lookRig == null)
                lookRig = GetComponentInChildren<Rig>();
        }

        public override void OnNetworkSpawn()
        {
            if (lookRig == null || viewPosition == null || headAimTarget == null)
                Debug.LogError($"[PlayerHeadAim] {name}: needs Look Rig, View Position and Head Aim Target. " +
                               "The head won't follow the aim.", this);

            // Anyone who joins while a player is already driving starts with head aim off.
            if (lookRig != null) lookRig.weight = IsDriving ? 0f : 1f;
        }

        private bool IsDriving => _riding != null && _riding.Mode == PlayerMode.Driver;

        /// <summary>Per-frame presentation. PlayerRoot calls this, in its frame order.</summary>
        internal void LateTick()
        {
            if (viewPosition == null || headAimTarget == null) return;

            // Driving: fade head aim out and leave the head on the driving animation.
            float targetWeight = IsDriving ? 0f : 1f;
            if (lookRig != null)
                lookRig.weight = Mathf.MoveTowards(lookRig.weight, targetWeight, blendSpeed * Time.deltaTime);

            // The target is used by the rig in the next animation pass.
            headAimTarget.position = viewPosition.position + _sightline.AimRotation * Vector3.forward * aimDistance;
        }
    }
}
