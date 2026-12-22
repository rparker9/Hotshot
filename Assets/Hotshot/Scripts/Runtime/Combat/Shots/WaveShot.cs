using System;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Combat
{
    /// <summary>
    /// No pellets: the cone is the shot (the Concusser). The shooter sends only the way it went (they aim it); the
    /// server's cone shoves everything in it and does the weapon's Damage, by the same falloff, to whatever has Health
    /// (no hitbox multipliers, no friendly fire). Its look (ConcussionWave, every machine) sweeps out from the
    /// shooter's eye along that way.
    /// </summary>
    [Serializable]
    public sealed class WaveShot : ShotType
    {
        [Tooltip("The wave's cone: how far, how wide, how hard it shoves. It also does the weapon's Damage. " +
                 "Length 0 = the shot does nothing.")]
        public ForceConeSettings cone = new() { length = 8f };

        [Header("Look")]
        [Tooltip("The wave that sweeps out (a thick wedge the cone's shape) and the flash where it passes through " +
                 "surfaces: a material with the Hotshot/Concussion Wave shader.")]
        public Material material;
        [Tooltip("The dust kicked up where the cone meets the ground or walls: a material with the Hotshot/Dust " +
                 "shader. Empty = no dust.")]
        public Material dustMaterial;
        [Tooltip("How much dust and grit, how big, how it moves.")]
        public WaveDust dust = new();
        [Tooltip("How long the front takes to reach the end of the cone (s).")]
        [Unit("s")][Min(0.02f)] public float sweepTime = 0.25f;

        public override ShotPayload OwnerFire(WeaponDefinition def, IShooter shooter, Vector3 origin, Vector3 way)
        {
            Show(shooter, way);
            return new ShotPayload { Origin = origin, Way = way };
        }

        public override bool ServerCheck(WeaponDefinition def, ref ShotPayload shot)
        {
            if (!IsDirection(shot.Way)) return false;   // not a direction (also rejects NaN)
            shot.Way.Normalize();
            return true;
        }

        public override void ServerFire(WeaponDefinition def, IShooter shooter, ref ShotPayload shot) =>
            ForceCone.ServerApply(def, cone, shooter, shot.Origin, shot.Way, hurts: true);

        public override void Present(WeaponDefinition def, IShooter shooter, in ShotPayload shot) => Show(shooter, shot.Way);

        /// <summary>The wave sweeping out from the shooter's eye (as this machine sees it) along the way it went.</summary>
        private void Show(IShooter shooter, Vector3 way)
        {
            if (material == null && dustMaterial == null) return;   // Validate warns
            ConcussionWave.Of(shooter.Root).Play(material, dustMaterial, dust, shooter.EyePosition, way, cone.length, cone.angle,
                                                 cone.angle * cone.aspect, sweepTime, shooter.Root);
        }

        public override void Validate(WeaponDefinition def)
        {
            if (cone.length <= 0f)
                Debug.LogWarning($"[WeaponDefinition] {def.name}: is a Wave shot with no Cone Length, so its shots do nothing.", def);
            if (dustMaterial == null)
                Debug.LogWarning($"[WeaponDefinition] {def.name}: is a Wave shot with no Dust Material, so it kicks up no dust. " +
                                 "Make one with the Hotshot/Dust shader.", def);
            if (material == null)
                Debug.LogWarning($"[WeaponDefinition] {def.name}: is a Wave shot with no Material, so its shots are invisible. " +
                                 "Make one with the Hotshot/Concussion Wave shader.", def);
        }
    }
}
