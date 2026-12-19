using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Glass: how cracked each window is from crashes. Looks only. Bullet cracks are holes (VehicleDamage.Holes.cs).
    ///
    /// SERVER: a crash cracks every window, the near ones the most, and crashes add up.
    /// EVERY MACHINE: hands it to the glass shader, beside the holes:
    ///   _DamageGlass      = (cracks 0..1 ahead of the middle, behind it, 0, 0). A door's glass has the same in both
    ///   _DamageGlassSplit = (the vehicle's forward on the object's axes xyz, how far along it the middle is, metres)
    /// </summary>
    public sealed partial class VehicleDamage
    {
        [Header("Glass")]
        [Tooltip("Crash speed (m/s) that starts to crack the windows")]
        [Unit("m/s")][SerializeField, Min(0f)] private float glassStartSpeed = 4f;
        [Tooltip("Crash speed (m/s) that cracks a window right beside it all over. Higher = tougher glass.")]
        [Unit("m/s")][SerializeField, Min(0.1f)] private float glassFullSpeed = 20f;
        [Tooltip("Cracks lost per m between the crash and the window (0.4 = 2.5 m away cracks nothing). Higher = only the nearest windows crack.")]
        [Unit("1/m")][SerializeField, Min(0f)] private float glassFalloff = 0.4f;
        [Tooltip("Middle of the cabin at window height (root-local, m)")]
        [SerializeField] private Vector3 glassCenter = new(0f, 1.85f, 0.1f);
        [Tooltip("From the middle to the side windows (x) and to the windshield and rear window (y), m")]
        [SerializeField] private Vector2 glassHalfSize = new(0.9f, 0.5f);

        private const float MinCrack = 0.15f;      // a crash that cracks a window at all leaves at least this
        private const float FullCrackReach = 1f;   // m: closer than this, distance costs nothing

        private static readonly int GlassId = Shader.PropertyToID("_DamageGlass");
        private static readonly int GlassSplitId = Shader.PropertyToID("_DamageGlassSplit");

        private NetworkList<float> _glass;   // server-written: cracks per window, on the VehicleZone it faces
        private bool _glassDirty;
        private float _crashGlassDealt;      // server: the hardest hit of the crash being resolved (see crashWindow)

        private void OnGlassListChanged(NetworkListEvent<float> change) => _glassDirty = true;

        private void ServerResetGlass()
        {
            _glass.Clear();
            for (int i = 0; i < ZoneCount; i++) _glass.Add(0f);
        }

        /// <summary>SERVER: a crash shakes the windows. One crash is several contacts: only what's harder than before adds.</summary>
        private void ServerCrackGlass(Vector3 worldPoint, float crashSpeed)
        {
            float strength = Mathf.InverseLerp(glassStartSpeed, glassFullSpeed, crashSpeed);
            float added = strength - _crashGlassDealt;
            if (added <= 0f) return;
            bool first = _crashGlassDealt <= 0f;
            _crashGlassDealt = strength;

            Vector3 point = transform.InverseTransformPoint(worldPoint);
            for (int i = 0; i < ZoneCount; i++)
            {
                float near = 1f - glassFalloff * Mathf.Max(0f, Vector3.Distance(point, WindowCenter((VehicleZone)i)) - FullCrackReach);
                if (near <= 0f) continue;
                float crack = added * near;
                if (first) crack = Mathf.Max(crack, MinCrack * near);
                _glass[i] = Mathf.Min(1f, _glass[i] + crack);
            }
        }

        private Vector3 WindowCenter(VehicleZone window) => glassCenter + window switch
        {
            VehicleZone.Front => new Vector3(0f, 0f, glassHalfSize.y),
            VehicleZone.Rear => new Vector3(0f, 0f, -glassHalfSize.y),
            VehicleZone.Left => new Vector3(-glassHalfSize.x, 0f, 0f),
            _ => new Vector3(glassHalfSize.x, 0f, 0f),
        };

        /// <summary>Every frame: hand the cracks to the shader, only when they changed.</summary>
        private void PresentGlass()
        {
            if (!_glassDirty || _glass.Count < ZoneCount) return;
            _glassDirty = false;

            foreach (Target target in _targets)
            {
                // A door's renderer is off to one side; the body has the windshield and the rear window.
                float x = transform.InverseTransformPoint(target.Renderer.transform.position).x;
                bool door = Mathf.Abs(x) > glassHalfSize.x * 0.5f;
                float side = door ? _glass[(int)(x < 0f ? VehicleZone.Left : VehicleZone.Right)] : 0f;

                Vector3 forward = target.RootToObject.MultiplyVector(Vector3.forward).normalized;
                Vector3 middle = target.RootToObject.MultiplyPoint3x4(glassCenter) * target.MetresPerUnit;

                target.Renderer.GetPropertyBlock(_block);
                _block.SetVector(GlassId, door
                    ? new Vector4(side, side, 0f, 0f)
                    : new Vector4(_glass[(int)VehicleZone.Front], _glass[(int)VehicleZone.Rear], 0f, 0f));
                _block.SetVector(GlassSplitId, new Vector4(forward.x, forward.y, forward.z, Vector3.Dot(forward, middle)));
                _block.SetFloat(MetresId, target.MetresPerUnit);
                target.Renderer.SetPropertyBlock(_block);
            }
        }
    }
}
