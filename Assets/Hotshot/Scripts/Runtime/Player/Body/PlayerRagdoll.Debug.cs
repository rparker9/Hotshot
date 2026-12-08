using UnityEngine;

namespace Hotshot.Player
{
    /// <summary>What the F3 readout (PlayerDebugOverlay) shows about this ragdoll. Read-only.</summary>
    public sealed partial class PlayerRagdoll
    {
        /// <summary>One or two lines of rich text for the debug overlay.</summary>
        public string DebugSummary()
        {
            if (!_ready) return "<color=#ff6060>not set up (see the errors)</color>";

            RagdollState net = _state.Value;
            string phase = _phase switch
            {
                Phase.Up => "Up",
                Phase.Down => "<color=#ffb040><b>DOWN</b></color>",
                _ => $"<color=#80c0ff>GETTING UP {_blend:0.00}</color>",
            };
            string netPhase = net.Down ? "down" : "up";
            string knock = net.Knockdowns == _knockdowns ? $"#{_knockdowns}" : $"<color=#ff6060>#{_knockdowns} vs net #{net.Knockdowns}</color>";

            float gap = RootGap();
            string gapText = gap > MaxRootGap ? $"<color=#ff6060>{gap:0.00} m</color>" : $"{gap:0.00} m";
            string body = PhysicsOn ? "   physics on" : "";
            string missed = _missedKnockdowns > 0 ? $"   missed {_missedKnockdowns}" : "";
            string poses = "";
            if (!IsOwner && _phase == Phase.Down)
            {
                (int count, float behind) = PoseBuffer();
                poses = count == 0 ? "   <color=#ff6060>no poses yet</color>" : $"   poses {count}, {behind * 1000f:0} ms behind";
            }
            string errors = _invariantErrors > 0 ? $"   <color=#ff6060><b>{_invariantErrors} invariant errors</b></color>" : "";

            return $"{phase} for {Time.time - _phaseStartTime:0.0}s   net {netPhase} {knock}{missed}\n" +
                   $"   root→pelvis {gapText}{body}{poses}{errors}";
        }
    }
}
