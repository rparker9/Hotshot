using UnityEngine;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// Holes, EVERY MACHINE: hands the hole list to the body and glass shaders. Visual only.
    ///
    /// Each renderer gets the hole list through a MaterialPropertyBlock, on its own object axes but in metres
    /// (the car's meshes are imported at scale 100, so raw object units would make every size in the shader wrong):
    ///   _DamageHoles[i]      = (hit point xyz, mark size), metres
    ///   _DamageHoleDirs[i]   = (shot direction xyz, 0)
    ///   _DamageHoleCount     = how many are in use
    ///   _DamageMetresPerUnit = what the shader multiplies its object-space position by to get metres
    /// The shader decides the look: the body draws a hole, the glass draws a crack. Both are in VehicleDamage.hlsl.
    /// A renderer with both materials (paint + glass) gets one block that both read.
    ///
    /// Assumes each renderer doesn't move relative to the vehicle root and has uniform scale (sizes are scaled
    /// by one factor). A property block also takes the renderer out of SRP Batcher batching; fine for a few
    /// renderers.
    /// </summary>
    public sealed partial class VehicleDamage
    {
        [Header("Holes: the renderers")]
        [Tooltip("Every renderer whose material uses the VehicleBody or VehicleGlass shader")]
        [SerializeField] private Renderer[] renderers = new Renderer[0];

        private static readonly int HolesId = Shader.PropertyToID("_DamageHoles");
        private static readonly int DirsId = Shader.PropertyToID("_DamageHoleDirs");
        private static readonly int CountId = Shader.PropertyToID("_DamageHoleCount");
        private static readonly int MetresId = Shader.PropertyToID("_DamageMetresPerUnit");

        private sealed class Target
        {
            public Renderer Renderer;
            public Matrix4x4 RootToObject;
            public float MetresPerUnit;   // object-space units -> metres
        }

        private Target[] _targets = new Target[0];
        private MaterialPropertyBlock _block;

        // Always the full shader size: a property block array can't change length once set.
        private readonly Vector4[] _holeData = new Vector4[HoleSlots];
        private readonly Vector4[] _holeDirs = new Vector4[HoleSlots];
        private bool _holesDirty;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        /// <summary>Awake: measure each renderer's place on the vehicle.</summary>
        private void InitHoles()
        {
            if (renderers.Length == 0)
                Debug.LogError($"[VehicleDamage] {name}: no Renderers assigned, so no holes or cracks show.", this);

            _block = new MaterialPropertyBlock();
            var targets = new System.Collections.Generic.List<Target>();
            foreach (Renderer renderer in renderers)
            {
                if (renderer == null)
                {
                    Debug.LogError($"[VehicleDamage] {name}: a Renderers element is empty.", this);
                    continue;
                }

                Matrix4x4 rootToObject = renderer.transform.worldToLocalMatrix * transform.localToWorldMatrix;
                targets.Add(new Target
                {
                    Renderer = renderer,
                    RootToObject = rootToObject,
                    MetresPerUnit = 1f / Mathf.Max(1e-6f, rootToObject.MultiplyVector(Vector3.forward).magnitude),
                });
            }
            _targets = targets.ToArray();

            HolesChanged += () => _holesDirty = true;
        }

        /// <summary>Every frame: hand the holes to the shaders, only when they changed.</summary>
        private void PresentHoles()
        {
            if (!_holesDirty) return;
            _holesDirty = false;
            ApplyHoles();
        }

        // ============================================================
        // APPLYING
        // ============================================================

        private void ApplyHoles()
        {
            var holes = _holes;
            int count = Mathf.Min(holes.Count, HoleSlots);

            foreach (Target target in _targets)
            {
                for (int i = 0; i < HoleSlots; i++)
                {
                    if (i < count)
                    {
                        VehicleHole hole = holes[i];
                        Vector3 p = target.RootToObject.MultiplyPoint3x4(Fold(hole.Point)) * target.MetresPerUnit;
                        Vector3 d = target.RootToObject.MultiplyVector(hole.Direction).normalized;
                        _holeData[i] = new Vector4(p.x, p.y, p.z, hole.Size);
                        _holeDirs[i] = new Vector4(d.x, d.y, d.z, 0f);
                    }
                    else
                    {
                        _holeData[i] = Vector4.zero;
                        _holeDirs[i] = Vector4.zero;
                    }
                }

                target.Renderer.GetPropertyBlock(_block);
                _block.SetVectorArray(HolesId, _holeData);
                _block.SetVectorArray(DirsId, _holeDirs);
                _block.SetFloat(CountId, count);
                _block.SetFloat(MetresId, target.MetresPerUnit);
                target.Renderer.SetPropertyBlock(_block);
            }
        }
    }
}
