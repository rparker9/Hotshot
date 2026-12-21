using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// Debugging: what the debug overlay (F3: CharacterDebugSubject) shows about this ragdoll, and the debug knockdown
    /// (the console's knockdown command, the overlay's Knock down button).
    /// </summary>
    public sealed partial class CharacterRagdoll
    {
        [Header("Debug knockdown (console, overlay)")]
        [Tooltip("How hard the debug knockdown (thrown the way you're looking, legs swept out) throws you (m/s, along where you're looking), plus Debug Lift upward.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float debugLaunchSpeed = 5f;
        [Unit("m/s")][SerializeField, Min(0f)] private float debugLift = 3f;

        /// <summary>
        /// SERVER: the debug knockdown (the console's knockdown, the overlay's button): thrown the way it's looking
        /// at Debug Launch Speed plus Debug Lift, pushed at the feet so the legs go out from under it.
        /// </summary>
        internal void ServerDebugKnockDown()
        {
            if (!_ready || !IsServer) return;
            Vector3 forward = Vector3.ProjectOnPlane(_player.AimDirection, Vector3.up);
            if (forward.sqrMagnitude < 1e-4f) forward = transform.forward;
            Vector3 launch = forward.normalized * debugLaunchSpeed + Vector3.up * debugLift;
            ServerKnockDown(launch, transform.position, Vector3.ProjectOnPlane(launch, Vector3.up));
        }

        /// <summary>For the debug overlay and @l: part of the physics skeleton, which isn't under the character.</summary>
        internal bool IsPhysicsBone(Transform part) => _physRoot != null && part.IsChildOf(_physRoot);

        /// <summary>This machine's part in this character's ragdoll, for logs and the readout.</summary>
        private string Role => IsServer ? (_player.IsLocal ? "host, own player: simulates"
                                           : IsOwner ? "server, its NPC: simulates" : "server: simulates")
                                        : (IsOwner ? "owner: plays back, moves the root" : "client: plays back");

        /// <summary>For the debug overlay's tag: down or getting up (with how long), else nothing.</summary>
        internal string DebugPhase(out Color colour)
        {
            colour = DebugStyle.Neutral;
            if (!_ready || _phase == Phase.Up) return "";
            float time = Time.time - _phaseStartTime;
            if (_phase == Phase.Dead)
            {
                colour = DebugStyle.Bad;
                return "DEAD";
            }
            if (_phase == Phase.Down)
            {
                colour = DebugStyle.Warn;
                return $"DOWN {time:0.0}s" + (_stun.IsOn ? $" STUNNED {_stun.Left:0.0}s" : "");   // stun: host only
            }
            colour = DebugStyle.Vehicle;
            return $"GETTING UP {_blend:0.00}";
        }

        /// <summary>The debug overlay's Ragdoll section: phase, network, this machine's part, and anything wrong.</summary>
        internal void DebugRows(DebugSheet sheet)
        {
            if (!_ready)
            {
                sheet.Row("State", "not set up (see the errors)", DebugStyle.Bad);
                return;
            }
            RagdollState net = _state.Value;
            string phase = _phase switch { Phase.Up => "Up", Phase.Down => "DOWN", Phase.Dead => "DEAD", _ => $"GETTING UP {_blend:0.00}" };
            Color phaseColour = _phase switch
            {
                Phase.Up => DebugStyle.Text, Phase.Down => DebugStyle.Warn, Phase.Dead => DebugStyle.Bad, _ => DebugStyle.Vehicle,
            };
            sheet.Row("Phase", $"{phase} for {Time.time - _phaseStartTime:0.0}s", phaseColour);

            bool agrees = net.Knockdowns == _knockdowns;
            sheet.Row("Net", $"{(net.Dead ? "dead" : net.Down ? "down" : "up")} #{net.Knockdowns}" + (agrees ? "" : $" (here #{_knockdowns})"),
                      agrees ? (Color?)null : DebugStyle.Bad);
            if (_missedKnockdowns > 0) sheet.Row("Missed", $"{_missedKnockdowns} knockdowns", DebugStyle.Warn);
            sheet.Row("Here", Role);
            if (IsServer && _stun.IsOn) sheet.Row("Stunned", $"{_stun.Left:0.0}s left", DebugStyle.Warn);
            DebugImpactRow(sheet);
            DebugShotRow(sheet);

            float gap = RootGap();
            sheet.Row("Root gap", $"{gap:0.00} m{(PhysicsOn ? ", simulating" : "")}", gap > MaxRootGap ? DebugStyle.Bad : (Color?)null);
            if (!IsServer && IsLimp)
            {
                (int count, float behind) = PoseBuffer();
                sheet.Row("Poses", count == 0 ? "none yet" : $"{count}, {behind * 1000f:0} ms behind",
                          count == 0 ? DebugStyle.Bad : (Color?)null);
            }
            if (_invariantErrors > 0) sheet.Row("Errors", $"{_invariantErrors} invariant errors", DebugStyle.Bad);
        }
    }
}
