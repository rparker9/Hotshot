using System;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>
    /// A heat beam (the Supercritical): whatever it's held on heats up until it explodes (World's Elements.Critical.cs: how
    /// long, how big). Each shot is Firing > Interval seconds of beam. The shooter's machine says which body it's on; the
    /// server checks that. It does no damage itself. Nothing that can heat up there: held still, it leaves the ground burning.
    /// The vehicle you stand on can be heated (it boosts); the one you sit in is ignored, like every shot.
    /// Shots come a few times a second but show as one unbroken beam (HeldBeam, one per shooter).
    /// </summary>
    [Serializable]
    public sealed class HeatShot : ShotType
    {
        private const float ServerSlack = 1f;    // m, besides the shooter's tolerance: bodies sway
        private const float ServerAngle = 1.5f;  // degrees

        [Tooltip("How far off the crosshair the beam still catches something (its radius). Higher = more forgiving aim.")]
        [Unit("m")][Range(0f, 0.5f)] public float radius = 0.12f;

        [Header("Look")]
        [Tooltip("The beam (Hotshot/Heat Beam).")]
        public Material beam;
        [Tooltip("How thick the beam looks, glow included.")]
        [Unit("m")][Min(0.01f)] public float width = 0.16f;
        [Tooltip("How bright the light where it lands gets, as what it's on heats up. 0 = none.")]
        [Min(0f)] public float light = 4f;

        public override ShotPayload OwnerFire(WeaponDefinition def, IShooter shooter, Vector3 origin, Vector3 way)
        {
            Show(def, shooter);
            var shot = new ShotPayload { Origin = origin, Way = way };
            if (!Cast(def, shooter, origin, way, out RaycastHit hit)) return shot;
            Elements target = Elements.Of(hit.collider);
            if (target == null) return shot;
            shot.HasTarget = true;
            shot.Target = target.NetworkObject;
            return shot;
        }

        public override bool ServerCheck(WeaponDefinition def, ref ShotPayload shot)
        {
            if (!IsDirection(shot.Way)) return false;   // not a direction (also rejects NaN)
            shot.Way.Normalize();
            return true;
        }

        public override void ServerFire(WeaponDefinition def, IShooter shooter, ref ShotPayload shot)
        {
            var lighter = new Elements.Lighter(shooter.OwnerClientId, shooter.Root);
            Elements target = ArcShot.TargetOf(shot);
            if (target != null)
            {
                float slack = shooter.HitTolerance + ServerSlack;
                if (target.transform != shooter.Root && CriticalBlast.CanHeat(target) &&
                    ArcShot.Reaches(target, shooter, shot.Origin, shot.Way, def.damage.range + slack, ServerAngle, slack, out _, out _))
                    target.ServerSuperheat(def.firing.interval, lighter);
                return;
            }
            if (!Cast(def, shooter, shot.Origin, shot.Way, out RaycastHit hit) || WorldBodies.Of(hit.collider) != null) return;
            Elements own = ArcShot.ElementsOf(shooter.Root);   // any body can light the ground
            if (own != null && HeldBeam.Of(shooter.Root).ServerLights(hit.point, own.Settings))
                own.ServerLightGround(hit.point, hit.normal, lighter);
        }

        public override void Present(WeaponDefinition def, IShooter shooter, in ShotPayload shot) => Show(def, shooter);

        public override void Validate(WeaponDefinition def)
        {
            if (beam == null)
                Debug.LogWarning($"[WeaponDefinition] {def.name}: is a Heat shot with no Beam, so its beam is invisible. Assign Materials/Weapons/Heat Beam.", def);
        }

        /// <summary>What the beam is on, from here.</summary>
        internal bool Cast(WeaponDefinition def, IShooter shooter, Vector3 origin, Vector3 way, out RaycastHit hit) =>
            ShotQuery.Cast(origin, way, 0f, def.damage.range, shooter.HitMask, shooter.Root, shooter.Vehicle, out hit) &&
            Elements.Of(hit.collider) != null || CastWide(def, shooter, origin, way, ref hit);

        /// <summary>A thin ray found no body: a thicker one may. If that doesn't either, the thin one's hit stands.</summary>
        private bool CastWide(WeaponDefinition def, IShooter shooter, Vector3 origin, Vector3 way, ref RaycastHit hit)
        {
            if (radius > 0f && ShotQuery.Cast(origin, way, radius, def.damage.range, shooter.HitMask, shooter.Root, shooter.Vehicle,
                                              out RaycastHit wide) && Elements.Of(wide.collider) != null)
            {
                hit = wide;
                return true;
            }
            return hit.collider != null;
        }

        private void Show(WeaponDefinition def, IShooter shooter)
        {
            HeldBeam held = HeldBeam.Of(shooter.Root);
            held.Feed(this, def, shooter);
            if (held.On != null)
                HitReactions.PlayImpact(null, def.fx.impact, def.sound.impact, held.End, held.Normal, withSound: false, on: held.On);
        }
    }
}
