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

            Vector3 gap = pelvis.position - transform.position;
            gap.y = 0f;
            string hold = _holdingRoot ? $"   <color=#80c0ff>holding root</color> {Vector3.Distance(transform.position, _heldRoot):0.00} m" : "";
            string missed = _missedKnockdowns > 0 ? $"   missed {_missedKnockdowns}" : "";
            string errors = _invariantErrors > 0 ? $"   <color=#ff6060><b>{_invariantErrors} invariant errors</b></color>" : "";

            return $"{phase} for {Time.time - _phaseStartTime:0.0}s   net {netPhase} {knock}{missed}\n" +
                   $"   root→pelvis {gap.magnitude:0.00} m{hold}{errors}";
        }
    }
}
