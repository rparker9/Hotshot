using Unity.Netcode;
using UnityEngine;
using Hotshot.Characters;

namespace Hotshot.Claimants
{
    /// <summary>
    /// The network side of ClaimantMotor. Only the server's decisions are synced: its situation, its goal, how it
    /// got into the air, how fast it can run, who it's after and what each arm is for. Every machine does the moving
    /// itself, beside its own copy of the vehicle, so the claimant never trails the truck you see. While it runs, the
    /// others also lean toward where the server has it, or small differences would add up over a long chase.
    /// ClaimantMotor.cs is the movement.
    /// </summary>
    public sealed partial class ClaimantMotor
    {
        private readonly NetworkVariable<ClaimantSituation> _netSituation = new(ClaimantSituation.Ground);
        private readonly NetworkVariable<ClaimantGoal> _netGoal = new();
        private readonly NetworkVariable<ClaimantFlight> _netFlight = new();
        private readonly NetworkVariable<uint> _netJobs = new(0u);
        private readonly NetworkVariable<float> _netSpeed = new(0f);
        private readonly NetworkVariable<NetworkObjectReference> _netPrey = new();
        private readonly NetworkVariable<Vector3> _netOffset = new();   // from Anchor, in world axes

        public override void OnNetworkSpawn()
        {
            if (TryGetComponent(out ClaimantMind mind)) mind.enabled = IsServer;   // only the server decides
            else Debug.LogError($"[ClaimantMotor] {name}: no ClaimantMind, so it will only ever run.", this);

            if (IsServer) _netGoal.Value = Goal.Rounded();
            Goal = _netGoal.Value;
            Flight = _netFlight.Value;
            Begin(_netSituation.Value);   // joined late: start in whatever it's doing
        }

        public override void OnNetworkDespawn()
        {
            if (TryGetComponent(out ClaimantMind mind)) mind.enabled = false;
        }

        /// <summary>SERVER: go after this person. Null: back to the cargo.</summary>
        public void ServerSetPrey(CharacterRoot prey)
        {
            if (!RequireServer() || prey == Prey) return;
            Prey = prey;
            _netPrey.Value = prey != null ? new NetworkObjectReference(prey.NetworkObject) : default;
        }

        /// <summary>
        /// Change situation. The movement calls this on every machine; only the server's counts, and the others
        /// follow it (NetTick).
        /// </summary>
        private void Decide(ClaimantSituation next)
        {
            if (!IsServer) return;
            _netSituation.Value = next;
            Enter(next);
        }

        /// <summary>Into the air, like this. Like Decide, only the server's counts.</summary>
        private void Launch(ClaimantFlight flight)
        {
            if (!IsServer) return;
            Flight = _netFlight.Value = flight;
            Decide(ClaimantSituation.Air);
        }

        /// <summary>Every frame. Server: publish its goal and the arms' jobs. Others: catch up with the server.</summary>
        private void NetTick()
        {
            if (IsServer)
            {
                // Only sent when they change.
                _netGoal.Value = Goal.Rounded();
                _netJobs.Value = Jobs.Bits;
                _netSpeed.Value = Mathf.Round(Speed * 2f) / 2f;

                Vector3 offset = transform.position - Anchor;
                if (Lean && Vector3.Distance(offset, _netOffset.Value) > 0.25f) _netOffset.Value = offset;
                return;
            }
            Goal = _netGoal.Value;       // before the situation: a leap needs to know where to land...
            Flight = _netFlight.Value;   // ...and what kind of flight it is
            Prey = _netPrey.Value.TryGet(out NetworkObject prey) ? prey.GetComponent<CharacterRoot>() : null;
            if (Situation != _netSituation.Value) Enter(_netSituation.Value);
            Jobs = new ClaimantJobs { Bits = _netJobs.Value };
            Speed = _netSpeed.Value;
            if (Lean) LeanToward(Anchor + _netOffset.Value);
        }

        /// <summary>
        /// Whether the others ease toward the server's position: running with the vehicle or home, and lying dead. Not
        /// in the air, or on the vehicle, or running at someone: those work themselves out from what they're next to.
        /// </summary>
        private bool Lean => (OnGround && IsWithVehicle) || (HasLeftVehicle && den != null);
        private bool HasLeftVehicle => Situation == ClaimantSituation.Dead || (OnGround && Goal.Kind == GoalKind.Den);
        /// <summary>What its position is measured from: the vehicle or, once it has left that, its den.</summary>
        private Vector3 Anchor => HasLeftVehicle && den != null ? den.position : Vehicle.position;

        /// <summary>Ease toward where the server has it. Too far out to ease (joined late): go straight there.</summary>
        private void LeanToward(Vector3 position)
        {
            Vector3 shift = Flat(position - transform.position);
            if (shift.magnitude < 10f) shift *= 1f - Mathf.Exp(-3f * Time.deltaTime);
            Vector3 eased = transform.position + shift;
            transform.position = OnGround ? Ground(eased) : eased;
        }
    }
}