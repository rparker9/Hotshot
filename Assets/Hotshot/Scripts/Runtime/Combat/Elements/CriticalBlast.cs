using System.Collections.Generic;
using UnityEngine;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>
    /// SERVER: the explosion of a body that went critical (World's Elements.Critical.cs says when). It superheats what's near,
    /// so stacks go off one after another, then throws and hurts it like any blast (BlastEffect). The body itself, if it has
    /// health, loses a share of its maximum instead of the blast's damage.
    /// </summary>
    public static class CriticalBlast
    {
        private static readonly BlastEffect Blast = new();
        private static readonly List<Elements> Near = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Listen()
        {
            Elements.ServerWentCritical -= Server;
            Elements.ServerWentCritical += Server;
        }

        private static void Server(Elements body, Elements.CriticalMass critical)
        {
            ElementSettings settings = body.Settings;
            Elements.Lighter lighter = critical.Lighter;

            Elements.Near(critical.At, critical.Radius, Near);
            foreach (Elements other in Near)
            {
                if (other == body || !CanHeat(other)) continue;
                float share = 1f - Vector3.Distance(critical.At, other.Surface(critical.At)) / critical.Radius;
                if (share > 0f) other.ServerSuperheat(settings.chainHeat * share, lighter);
            }

            Blast.radius = critical.Radius;
            Blast.launchSpeed = settings.criticalLaunch;
            Blast.lift = settings.criticalLift;
            body.TryGetComponent(out Health own);
            Blast.ServerBlast(critical.At, critical.Damage, ~0, lighter.ClientId, lighter.Root, unhurt: own);

            if (own == null || !own.DamagedByPlayers) return;
            own.ServerApplyDamage(new DamageInfo
            {
                Amount = own.Max * settings.criticalShare,
                Point = critical.At,
                Direction = Vector3.up,
                AttackerClientId = lighter.ClientId,
                Attacker = lighter.Root,
            });
        }

        /// <summary>Friendly fire off (Health > Damaged By Players): players can't be heated either.</summary>
        public static bool CanHeat(Elements body) => !body.TryGetComponent(out Health health) || health.DamagedByPlayers;
    }
}
