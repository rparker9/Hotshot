using System;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>Where the gun sits in the hands (WeaponDefinition.holding; CharacterWeaponPose, every body, and
    /// PlayerCamera's sight-line slide). Relative to the eyes: x right, y up, z forward.</summary>
    [Serializable]
    public sealed class HoldingSettings
    {
        [Tooltip("Where the gun's handle sits at the hip, relative to the eyes (x right, y up, z forward). " +
                 "Tune in Play Mode, looking from outside as well as through the camera.")]
        [Unit("m")] public Vector3 hipPosition = new(0.14f, -0.2f, 0.22f);
        [Tooltip("The gun's tilt at the hip (pitch, yaw, roll). 0 = barrel straight ahead.")]
        [Unit("°")] public Vector3 hipRotation = Vector3.zero;
        [Tooltip("Where the gun model's Sight sits when aiming, relative to the eyes (x right, y up, z forward). " +
                 "Everyone sees this pose, so make it what looks right from OUTSIDE: a shouldered gun's stock in the shoulder, sight a little " +
                 "below and right of the eye (~0.03, -0.04, 0.15); a compact one out at arm's length (~0, -0.05, 0.5). The camera slides by " +
                 "x and y onto the sight line, so keep those to a few cm.")]
        [Unit("m")] public Vector3 adsSightPosition = new(0.03f, -0.04f, 0.15f);
    }
}
