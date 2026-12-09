using UnityEngine;
using UnityEngine.Animations.Rigging;

namespace Hotshot.Characters
{
    /// <summary>
    /// Head aim: turns the head (Multi-Aim rig) along the sightline's aim, the same one the gun follows: exact for
    /// you, smoothed synced aim for others. Driving, it fades out and leaves the head to the driving animation (eyes
    /// on the road). On foot and as a passenger the head follows the aim.
    ///
    /// Runs earlier in the frame than the eyes (CharacterRoot calls HeadAimTick after the legs, before the upper body):
    /// the target it sets is used by the rig in the next animation pass.
    /// </summary>
    public sealed partial class CharacterSightline
    {
        [Header("Head aim")]
        [Tooltip("Rig containing a Multi-Aim constraint on the head/neck that targets Head Aim Target. " +
                 "Empty = the first Rig below the character.")]
        [SerializeField] private Rig lookRig;
        [SerializeField] private Transform viewPosition;
        [SerializeField] private Transform headAimTarget;
        [SerializeField] private float aimDistance = 10f;
        [Tooltip("How fast head aim fades in/out when taking or leaving the driver's seat (per second)")]
        [SerializeField] private float blendSpeed = 4f;

        private bool IsDriving => _player.Riding != null && _player.Riding.Mode == CharacterMode.Driver;

        private void InitHeadAim()
        {
            if (lookRig == null) lookRig = GetComponentInChildren<Rig>();
        }

        private void SpawnHeadAim()
        {
            if (lookRig == null || viewPosition == null || headAimTarget == null)
                Debug.LogError($"[CharacterSightline] {name}: head aim needs Look Rig, View Position and Head Aim Target. " +
                               "The head won't follow the aim.", this);

            // Anyone who joins while someone is already driving starts with head aim off.
            if (lookRig != null) lookRig.weight = IsDriving ? 0f : 1f;
        }

        /// <summary>Per-frame presentation, the head's part. CharacterRoot calls this, in its frame order.</summary>
        internal void HeadAimTick()
        {
            if (viewPosition == null || headAimTarget == null) return;

            // Driving: fade head aim out and leave the head on the driving animation.
            float targetWeight = IsDriving ? 0f : 1f;
            if (lookRig != null)
                lookRig.weight = Mathf.MoveTowards(lookRig.weight, targetWeight, blendSpeed * Time.deltaTime);

            // The target is used by the rig in the next animation pass.
            headAimTarget.position = viewPosition.position + AimRotation * Vector3.forward * aimDistance;
        }
    }
}
