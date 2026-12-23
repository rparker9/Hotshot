using UnityEngine;

namespace Hotshot.Combat
{
    /// <summary>
    /// Marks the points on a gun model. Put it on the root of the gun prefab. These are the gun's SHAPE (where
    /// its parts are); how it's held lives on the WeaponDefinition.
    ///
    /// Convention:
    ///   - The root sits where the RIGHT HAND holds the gun (the handle).
    ///   - Root +Z points down the barrel, +Y up, scale 1. Rotate the mesh child to fit, never the root.
    ///   - The points below are direct children of the root.
    /// Spawned colliders are disabled, so the gun never blocks anything.
    /// </summary>
    public sealed class WeaponModel : MonoBehaviour
    {
        [Tooltip("End of the barrel: tracers and projectiles start here")]
        [SerializeField] private Transform muzzle;
        [Tooltip("The left (support) hand goes here, on every body: the fore-end of a two-handed gun, or under the " +
                 "right hand on a compact one. Rotate it so the left palm wraps the gun. Empty = one-handed.")]
        [SerializeField] private Transform leftHandGrip;
        [Tooltip("The point that lines up with your eye when aiming (rear sight, or a scope's eyepiece). The " +
                 "weapon's ADS Sight Position says where it sits; the camera slides onto its line.")]
        [SerializeField] private Transform sight;
        [Tooltip("The parts that spin and spark while it fires (the Arc Chainer's rings). Empty = none.")]
        [SerializeField] private WeaponCoils coils;

        public Transform Muzzle => muzzle;
        public Transform LeftHandGrip => leftHandGrip;
        public Transform Sight => sight;
        public bool HasCoils => coils != null;

        /// <summary>One shot from this gun, on every machine.</summary>
        /// <param name="local">It's your own gun.</param>
        public void OnFired(WeaponDefinition def, bool local)
        {
            if (coils != null) coils.OnFired(def, local);
        }

        /// <summary>Spawn a copy under a parent, zeroed, with colliders off.</summary>
        public static WeaponModel Spawn(WeaponModel prefab, Transform parent)
        {
            WeaponModel model = Instantiate(prefab, parent, false);
            model.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

            foreach (var col in model.GetComponentsInChildren<Collider>(true))
                col.enabled = false;

            return model;
        }

        public void SetVisible(bool visible)
        {
            if (gameObject.activeSelf != visible)
                gameObject.SetActive(visible);
        }
    }
}
