using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Audio;
using Hotshot.Core;
using Hotshot.World;
using Random = UnityEngine.Random;

namespace Hotshot.Combat
{
    /// <summary>
    /// Lightning (the Arc Chainer): it snaps to the body nearest the crosshair, then jumps on through others (ArcStrike), less
    /// each time. The shooter's machine picks the first body and shows the bolt to it at once; the server checks that claim,
    /// works out the jumps and does the damage (the weapon's, no hitbox multipliers) and charge, and shows everyone the jumps.
    /// It never strikes the shooter. The vehicle they ride (seated, or standing on it) passes it on unharmed. It never seeks a
    /// player, but pointing straight at one, or a jump, strikes them.
    /// With nobody to strike it's only looks: the stream pours onto whatever is ahead, or out to the weapon's Range.
    /// Shots come many times a second, but show as one unbroken stream (HeldArc, one per shooter), and it holds on: whoever it's
    /// on keeps it until they're out of Angle, or someone else is clearly nearer the crosshair.
    /// </summary>
    [Serializable]
    public sealed class ArcShot : ShotType
    {
        private const float WallGap = 0.3f;     // m: a wall this close to the target doesn't shield it (what it stands on)
        private const float ServerSlack = 1f;   // m, besides the shooter's tolerance: it strikes whole bodies, which sway
        private const float LesserTarget = 0.5f;   // of Angle: how much further off the crosshair dead things and props count
        private const float Grip = 0.4f;           // of Angle: how much nearer the crosshair whoever it's on already counts
        private const float ScorchEvery = 0.2f;    // m between scorch marks
        private const float ScorchLife = 4f;       // s

        [Tooltip("How far off the crosshair a target may be. Higher = more forgiving aim.")]
        [Unit("°")][Range(0.5f, 30f)] public float angle = 6f;
        [Tooltip("How many more bodies it jumps to after the first. How far it jumps is in Data/World/Elements.")]
        [Range(0, 12)] public int jumps = 4;
        [Tooltip("Share of the damage and charge left after each jump. Higher = the end of the chain hurts more.")]
        [Range(0.1f, 1f)] public float keep = 0.75f;
        [Tooltip("Charge each bolt gives, toward a stun: a person takes 100, and it drains by 20 a second. Higher = stuns sooner.")]
        [Min(0f)] public float charge = 12f;

        [Header("Look")]
        [Tooltip("The lightning (Prefabs/FX_Arc).")]
        public ArcBolt bolt;
        [Tooltip("How thick the bolt from the gun is. The jumps are about 0.09.")]
        [Unit("m")][Min(0.01f)] public float width = 0.17f;
        [Tooltip("How strong the stream looks from a standstill, as a share of its full look (thickness, wildness, forks, sparks, " +
                 "light); it grows with the barrel's spin. Lower = a thinner start. 1 = always full. Only with Firing > Spin Up. " +
                 "The jumps between bodies grow by themselves, as the hits come faster.")]
        [Range(0.05f, 1f)] public float startLook = 0.35f;
        [Tooltip("How far the stream wanders from its path, as a share of its length. Higher = wilder.")]
        [Range(0f, 0.3f)] public float writhe = 0.06f;
        [Tooltip("How quickly the loose end catches up with your aim. Lower = it trails further and whips more.")]
        [Range(1f, 40f)] public float follow = 9f;
        [Tooltip("Short branches a second, off the stream along its length.")]
        [Range(0f, 60f)] public float forks = 18f;
        [Tooltip("Small arcs spitting off the muzzle, per shot (spread evenly between shots).")]
        [Range(0, 8)] public int crackle = 2;
        [Tooltip("How bright the flickering light at the muzzle gets. 0 = none.")]
        [Min(0f)] public float light = 4.5f;
        [Tooltip("Burnt onto what the loose end touches (Prefabs/Weapons/FX_Scorch). It faces +Z into the surface.")]
        public GameObject scorch;

        private static Collider[] s_found = new Collider[128];
        private static readonly HashSet<Elements> s_seen = new();

        // ============================================================
        // THE FOUR STEPS
        // ============================================================

        public override ShotPayload OwnerFire(WeaponDefinition def, IShooter shooter, Vector3 origin, Vector3 way)
        {
            Elements target = Pick(def, shooter, origin, way);
            Show(def, shooter, target);
            var shot = new ShotPayload { Origin = origin, Way = way };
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
            Elements first = TargetOf(shot);
            float slack = shooter.HitTolerance + ServerSlack;
            if (first == null || !CanStrike(first, shooter) ||
                !Reaches(first, shooter, shot.Origin, shot.Way, def.damage.range + slack, angle, slack, out Vector3 at, out _))
            {
                shot.HasTarget = false;   // refused: the others see it go wide, as nothing happens
                return;
            }
            ArcStrike.Server(first, shot.Origin, def.damage.At(Vector3.Distance(shot.Origin, at)), charge, jumps, keep,
                             shooter.OwnerClientId, shooter.Root, never: ElementsOf(shooter.Root), unharmed: ElementsOf(shooter.Ride),
                             jumpsOnly: true);
        }

        public override void Present(WeaponDefinition def, IShooter shooter, in ShotPayload shot) =>
            Show(def, shooter, TargetOf(shot));

        public override void Validate(WeaponDefinition def)
        {
            if (scorch == null)
                Debug.LogWarning($"[WeaponDefinition] {def.name}: is an Arc shot with no Scorch, so it leaves no marks. Assign Prefabs/Weapons/FX_Scorch.", def);
            if (bolt == null)
                Debug.LogWarning($"[WeaponDefinition] {def.name}: is an Arc shot with no Bolt, so its lightning is invisible. Assign Prefabs/FX_Arc.", def);
        }

        // ============================================================
        // WHO IT STRIKES
        // ============================================================

        /// <summary>
        /// OWNER: what the crosshair is on, if lightning can strike it; else the body nearest the crosshair, inside Angle, with
        /// no wall between. The living come before the dead and props, a little. Null = nothing.
        /// </summary>
        private Elements Pick(WeaponDefinition def, IShooter shooter, Vector3 origin, Vector3 way)
        {
            float range = def.damage.range;
            if (ShotQuery.Cast(origin, way, 0f, range, shooter.HitMask, shooter.Root, shooter.Vehicle, out RaycastHit ahead))
            {
                Elements straight = Elements.Of(ahead.collider);
                if (straight != null && CanStrike(straight, shooter)) return straight;
            }

            float radius = range * Mathf.Tan(angle * Mathf.Deg2Rad);
            int count;
            while ((count = Physics.OverlapCapsuleNonAlloc(origin, origin + way * range, radius, s_found, shooter.HitMask,
                                                           QueryTriggerInteraction.Ignore)) == s_found.Length)
                s_found = new Collider[s_found.Length * 2];   // full: there may be more

            s_seen.Clear();
            Elements held = HeldArc.TargetOf(shooter.Root);
            Elements best = null;
            float bestScore = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                Elements body = Elements.Of(s_found[i]);
                if (body == null || !s_seen.Add(body) || !CanStrike(body, shooter) || IsPlayer(body)) continue;
                if (!Reaches(body, shooter, origin, way, range, angle, 0f, out _, out float off)) continue;
                bool alive = body.TryGetComponent(out Health health) && !health.IsDead;
                float score = off + (alive ? 0f : angle * LesserTarget) - (body == held ? angle * Grip : 0f);
                if (score >= bestScore) continue;
                best = body;
                bestScore = score;
            }
            return best;
        }

        private static bool CanStrike(Elements body, IShooter shooter) =>
            body.enabled && !body.IsInside && body.transform != shooter.Root && (shooter.Ride == null || body.transform != shooter.Ride);

        private static bool IsPlayer(Elements body) => body.NetworkObject != null && body.NetworkObject.IsPlayerObject;

        /// <summary>Close enough to the way the shot went, in range, and no wall between.</summary>
        /// <param name="angle">How wide the cone is, either side (degrees).</param>
        /// <param name="slack">Extra room beside the cone (m).</param>
        /// <param name="off">How far off the way it is (degrees).</param>
        internal static bool Reaches(Elements body, IShooter shooter, Vector3 origin, Vector3 way, float range, float angle, float slack, out Vector3 at, out float off)
        {
            float along = Mathf.Clamp(Vector3.Dot(body.Center - origin, way), 0.1f, range);
            Vector3 axis = origin + way * along;
            at = body.Surface(axis);   // its nearest edge, so a big body counts by where it is, not where its middle is
            Vector3 to = at - origin;
            float distance = to.magnitude;
            off = Vector3.Angle(way, to);
            if (distance > range) return false;
            if (Vector3.Distance(axis, at) > along * Mathf.Tan(angle * Mathf.Deg2Rad) + slack) return false;
            return distance <= WallGap || !ShotQuery.Cast(origin, to / distance, 0f, distance - WallGap, shooter.LineOfSightBlockers,
                                                          shooter.Root, shooter.Vehicle, out _);
        }

        /// <summary>This machine's copy of the body a shot was sent with, or null (none, or it's gone here).</summary>
        internal static Elements TargetOf(in ShotPayload shot) =>
            shot.HasTarget && shot.Target.TryGet(out NetworkObject target) && target != null ? ElementsOf(target.transform) : null;

        internal static Elements ElementsOf(Transform root) =>
            root != null && root.TryGetComponent(out Elements elements) && elements.enabled ? elements : null;

        // ============================================================
        // LOOKS (the jumps are Elements' own)
        // ============================================================

        private void Show(WeaponDefinition def, IShooter shooter, Elements target)
        {
            HeldArc stream = HeldArc.Of(shooter.Root);
            stream.Feed(this, def, shooter, target);
            Vector3 at = stream.End, normal = stream.Normal;
            if (target != null && target.TryGetComponent(out IHitReactor body))
                body.Flinch(at, -normal, HitReactions.Strength(def.damage.amount));
            if (!stream.Lands) return;
            // The weapon's own impact on everything: lightning draws no blood.
            HitReactions.PlayImpact(null, def.fx.impact, def.sound.impact, at, normal, withSound: true, on: stream.On);
            if (scorch == null || stream.On == null || !stream.Scorches(ScorchEvery) || Elements.Of(stream.On) != null) return;
            GameObject mark = FxPool.Play(scorch, at, Quaternion.LookRotation(-normal, Random.onUnitSphere), life: ScorchLife);
            if (stream.On.attachedRigidbody != null) FxPool.Follow(mark, stream.On.transform);
        }
    }
}
