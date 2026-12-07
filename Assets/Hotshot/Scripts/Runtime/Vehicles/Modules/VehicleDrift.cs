using UnityEngine;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// OBSOLETE: merged into VehicleHandling. Kept for one step only, so Hotshot > Refactor > Step 3 can copy its Inspector
    /// values across. It does nothing. Delete this file after running the migration.
    /// </summary>
    [AddComponentMenu("")]
    public sealed class VehicleDrift : MonoBehaviour
    {
#pragma warning disable CS0414, CS0169, CS0649   // values are only read by the migration, through SerializedObject
        [SerializeField] private float minSpeed;
        [SerializeField] private float sideThreshold;
        [SerializeField] private float rearGrip;
        [SerializeField] private float frontGrip;
        [SerializeField] private float gripOutTime;
        [SerializeField] private float gripReturnTime;
        [SerializeField] private float tightTurnRate;
        [SerializeField] private float wideTurnRate;
        [SerializeField] private float yawResponse;
        [SerializeField] private float slipAngle;
        [SerializeField] private float followGain;
        [SerializeField] private float maxFollowRate;
        [SerializeField] private float slideDrag;
        [SerializeField] private float endSpeed;
        [SerializeField] private float brakeEnds;
        [SerializeField] private float exitDriveAfter;
        [SerializeField] private float exitDriveSpeed;
        [SerializeField] private float exitDriveTime;
#pragma warning restore CS0414, CS0169, CS0649
    }
}
