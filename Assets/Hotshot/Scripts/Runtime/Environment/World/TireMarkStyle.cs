using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// What tyres leave behind on one kind of ground: the marks (a ribbon laid under each wheel) and the spray
    /// thrown up. One asset per ground type (Road, Mud, ...). A GroundSurface points at one; ground without a
    /// GroundSurface uses the TireMarkSystem's Default Style (road).
    ///
    /// Marks have two causes, and the stronger wins:
    ///   - rolling (Rolling Alpha): soft ground takes a track just from driving over it. 0 on road.
    ///   - sliding (Skid Alpha): sideways slide, or a spinning or locked wheel. Rubber on road, deep smears in mud.
    ///
    /// Suggested starting values:
    ///   Road   rolling 0     skid 0.9   colour near-black   no spray
    ///   Mud    rolling 0.85  skid 1     colour dark brown   spray: brown clods
    /// </summary>
    [CreateAssetMenu(menuName = "Hotshot/World/Tire Mark Style", fileName = "TireMarks_")]
    public sealed class TireMarkStyle : ScriptableObject
    {
        [Header("Marks")]
        [Tooltip("Material for the marks. Its shader must use vertex colour (alpha fades the marks in and out): " +
                 "Universal Render Pipeline/Particles/Unlit or Particles/Lit, Surface Type Transparent, works.")]
        public Material material;

        [Tooltip("Colour multiplied into the material, per mark. Alpha is set by how hard the tyre marks the ground.")]
        public Color color = Color.white;

        [Tooltip("Width of one tyre's mark (m).")]
        [Unit("m")][Min(0.01f)] public float width = 0.25f;

        [Tooltip("How much wider the mark gets when the tyre slides fully sideways (1 = twice as wide).")]
        [Min(0f)] public float sidewaysSmear = 0.8f;

        [Tooltip("Metres the wheel travels between mark points. Smaller = smoother curves, more segments used up.")]
        [Unit("m")][Min(0.05f)] public float segmentLength = 0.3f;

        [Tooltip("Texture repeats along the mark per mark-width of length (1 = a square tile).")]
        [Min(0.01f)] public float tiling = 1f;

        [Header("When marks appear")]
        [Tooltip("Mark strength just from rolling over this ground (0 = none, as on road).")]
        [Range(0f, 1f)] public float rollingAlpha = 0f;

        [Tooltip("Mark strength at a full slide or spin.")]
        [Range(0f, 1f)] public float skidAlpha = 0.9f;

        [Tooltip("Sideways slide (m/s) where skid marks start, and where they're at full strength.")]
        public Vector2 slideRange = new(1.5f, 5f);

        [Header("Spray (optional)")]
        [Tooltip("Particle System prefab thrown up behind each wheel on this ground. Simulation Space must be World; " +
                 "its emission rate is set from code. Empty = no spray.")]
        public ParticleSystem spray;

        [Tooltip("Particles per second, per m/s of rolling speed.")]
        [Min(0f)] public float sprayPerSpeed = 4f;

        [Tooltip("Extra particles per second at a full slide or spin.")]
        [Min(0f)] public float sprayAtFullSlip = 60f;

        [Tooltip("No rolling spray below this speed (m/s). Spinning still sprays.")]
        [Unit("m/s")][Min(0f)] public float sprayMinSpeed = 1.5f;
    }
}
