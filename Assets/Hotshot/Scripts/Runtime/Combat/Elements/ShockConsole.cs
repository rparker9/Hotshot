using System.Collections.Generic;
using UnityEngine;
using Hotshot.Core;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>shock [x y z] [charge]: lightning, without a gun.</summary>
    public static class ShockConsole
    {
        private const float Damage = 10f, Keep = 0.8f;
        private const int Jumps = 4;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Register() => ConsoleCommands.Add(new ConsoleCommand
        {
            Name = "shock", OnHost = true, Summary = "Lightning that jumps between things",
            Args = new[] { ConsoleArg.Position(optional: true), ConsoleArg.Number("charge", optional: true) },
            Details = "Strikes the thing nearest the point (your crosshair if left out), within 2 m, and jumps to up to 4 more, " +
                      "losing a fifth each time. 10 damage. Charge is 1 to 1000, 130 if left out; 100 stuns a person. It comes after " +
                      "the position, so setting it means writing one.",
            Examples = new[] { "shock", "shock ~ ~1 ~", "shock ^ ^ ^5 400" },
            Run = call =>
            {
                Vector3 at = call.PositionOrCrosshair();
                float charge = call.OptionalNumber("charge", 1f, 1000f, 130f);
                call.End();
                Elements first = ElementsConsole.Near(at)[0];
                Transform me = call.Me != null ? call.Me.TargetObject.transform : null;
                ulong id = call.Me != null ? call.Me.TargetObject.OwnerClientId : 0;
                List<Elements> chain = ArcStrike.Server(first, at + Vector3.up * 3f, Damage, charge, Jumps, Keep, id, me);
                call.Say($"shocked {chain.Count}: {string.Join(" > ", chain.ConvertAll(e => e.name.Replace("(Clone)", "")))}");
            },
        });
    }
}
