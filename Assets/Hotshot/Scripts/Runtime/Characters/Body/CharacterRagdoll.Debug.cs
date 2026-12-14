using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// Debugging: what the F3 readout (CharacterDebugOverlay) shows about this ragdoll, and "Knock me down" in the debug
    /// menu (` to open; DebugCommands) that knocks your own player down on demand (editor and development builds only).
    /// </summary>
    public sealed partial class CharacterRagdoll
    {
        [Header("Debug (editor and development builds)")]
        [Tooltip("How hard the debug knockdown (thrown the way you're looking, legs swept out) throws you (m/s, along where you're looking), plus Debug Lift upward.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float debugLaunchSpeed = 5f;
        [Unit("m/s")][SerializeField, Min(0f)] private float debugLift = 3f;

        private bool _debugRegistered;

        /// <summary>Your own player only: once it's ready, add its command to the debug menu.</summary>
        private void Update()
        {
            if (_debugRegistered || !_ready || !IsSpawned || !_player.IsLocal || !Debug.isDebugBuild) return;
            _debugRegistered = true;
            DebugCommands.Add(this, "Player", "Knock me down", DebugKnockMeDown);
        }

        private void DebugKnockMeDown()
        {
            if (!_ready || !IsSpawned) return;

            if (_phase != Phase.Up || _player.IsSeated)
            {
                Debug.LogWarning($"[CharacterRagdoll] {name}: debug knockdown ignored ({(_player.IsSeated ? "seated" : _phase.ToString())}).", this);
                return;
            }

            Vector3 forward = Vector3.ProjectOnPlane(_player.AimDirection, Vector3.up);
            if (forward.sqrMagnitude < 1e-4f) forward = transform.forward;
            Vector3 launch = forward.normalized * debugLaunchSpeed + Vector3.up * debugLift;

            if (IsServer) DebugKnockDown(launch);   // the host's own player
            else DebugKnockdownRpc(launch);
        }

        /// <summary>SERVER: a debug knockdown from the owner. Refused in release builds.</summary>
        [Rpc(SendTo.Server)]
        private void DebugKnockdownRpc(Vector3 launch, RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
            if (!Debug.isDebugBuild)
            {
                Debug.LogWarning($"[CharacterRagdoll] SERVER refused a debug knockdown from {name}: not a development build.", this);
                return;
            }
            if (!(launch.sqrMagnitude < 2500f)) return;   // over 50 m/s, or NaN
            DebugKnockDown(launch);
        }

        /// <summary>SERVER: pushed along the launch at the feet, so the legs go out from under (it tumbles onto its back).</summary>
        private void DebugKnockDown(Vector3 launch)
        {
            Debug.Log($"[CharacterRagdoll] {name}: debug knockdown, launch {launch}.", this);
            ServerKnockDown(launch, transform.position, Vector3.ProjectOnPlane(launch, Vector3.up));
        }

        /// <summary>This machine's part in this character's ragdoll, for logs and the readout.</summary>
        private string Role => IsServer ? (_player.IsLocal ? "host, own player: simulates"
                                           : IsOwner ? "server, its NPC: simulates" : "server: simulates")
                                        : (IsOwner ? "owner: plays back, moves the root" : "client: plays back");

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
            string body = PhysicsOn ? "   simulating" : "";
            string missed = _missedKnockdowns > 0 ? $"   missed {_missedKnockdowns}" : "";
            string poses = "";
            if (!IsServer && _phase == Phase.Down)
            {
                (int count, float behind) = PoseBuffer();
                poses = count == 0 ? "   <color=#ff6060>no poses yet</color>" : $"   poses {count}, {behind * 1000f:0} ms behind";
            }
            string errors = _invariantErrors > 0 ? $"   <color=#ff6060><b>{_invariantErrors} invariant errors</b></color>" : "";

            return $"{phase} for {Time.time - _phaseStartTime:0.0}s   net {netPhase} {knock}{missed}   ({Role})\n" +
                   $"   root→pelvis {gapText}{body}{poses}{errors}";
        }
    }
}
