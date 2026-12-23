using System.Collections.Generic;
using UnityEngine;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>
    /// SERVER: electricity hits a body and jumps on through others (World's ArcChain): each is hurt and charged, less with
    /// every jump, flammable things catch fire, and every machine sees the lightning. Everything electric goes through here.
    /// </summary>
    public static class ArcStrike
    {
        /// <param name="from">Where the lightning comes from (world), for its looks.</param>
        /// <param name="charge">Toward a stun: a person is stunned at 100.</param>
        /// <param name="jumps">How many more bodies it goes through.</param>
        /// <param name="keep">Share of the damage and charge left after each jump.</param>
        /// <returns>The bodies it went through.</returns>
        public static List<Elements> Server(Elements first, Vector3 from, float damage, float charge, int jumps, float keep,
                                            ulong attackerClientId, Transform attacker)
        {
            List<Elements> chain = ArcChain.From(first, jumps);
            first.ServerShowArc(from, chain);   // before anyone dies of it

            float share = 1f;
            foreach (Elements body in chain)
            {
                body.ServerCharge(charge * share);
                if (body.IsFlammable) body.ServerIgnite(new Elements.Lighter(attackerClientId, attacker));
                if (body.TryGetComponent(out Health health) && health.DamagedByPlayers)
                    health.ServerApplyDamage(new DamageInfo
                    {
                        Amount = damage * share,
                        Point = body.Surface(from),
                        Direction = Vector3.zero,   // no way through: it leaves no bullet hole in the truck
                        AttackerClientId = attackerClientId,
                        Attacker = attacker,
                    });
                share *= keep;
            }
            return chain;
        }
    }
}
