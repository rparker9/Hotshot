using UnityEngine;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// OBSOLETE: merged into VehicleHandling. Kept for one step only, so Hotshot > Refactor > Step 3 can copy its Inspector
    /// values across. It does nothing. Delete this file after running the migration.
    /// </summary>
    [AddComponentMenu("")]
    public sealed class VehicleSteering : MonoBehaviour
    {
#pragma warning disable CS0414, CS0169, CS0649   // values are only read by the migration, through SerializedObject
        [SerializeField] private Transform axle;
        [SerializeField] private float maxSteerAngle;
        [SerializeField] private float steerSpeed;
        [SerializeField] private float steerAtHighSpeed;
        [SerializeField] private float highSpeed;
#pragma warning restore CS0414, CS0169, CS0649
    }
}
