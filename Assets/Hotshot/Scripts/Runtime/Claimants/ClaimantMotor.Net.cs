using Unity.Netcode;
using UnityEngine;
using Hotshot.Characters;

namespace Hotshot.Claimants
{
    /// <summary>
    /// The network side of ClaimantMotor. Only the server's decisions are synced: which state it's in, where it
    /// wants its body, how fast it can run, who it's after and what each arm is for. Every machine does the moving itself, beside its
    /// own copy of the vehicle, so the claimant never trails the truck you see. While it runs, the others also lean
    /// toward how far from the vehicle the server has it, or small differences would add up over a long chase.
    /// ClaimantMotor.cs is the movement.
    /// </summary>
    public sealed partial class ClaimantMotor
    {
        private readonly NetworkVariable<ClaimantState> _netState = new(ClaimantState.Running);
        private readonly NetworkVariable<Vector3> _netPlace = new(StartPlace);   // in the vehicle's space
        private readonly NetworkVariable<uint> _netJobs = new(0u);
        private readonly NetworkVariable<float> _netSpeed = new(0f);
        private readonly NetworkVariable<NetworkObjectReference> _netPrey = new();
        private readonly NetworkVariable<Vector3> _netOffset = new();   // on the ground: from Anchor, in world axes

        public override void OnNetworkSpawn()
        {
            if (TryGetComponent(out ClaimantMind mind)) mind.enabled = IsServer;   // only the server decides
            else Debug.LogError($"[ClaimantMotor] {name}: no ClaimantMind, so it will only ever run.", this);

            Place = _netPlace.Value;
            Begin(_netState.Value);   // joined late: start in whatever it's doing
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

        /// <summary>SERVER: it's gone, on every machine. The object stays in the scene, and ClaimantBody hides it.</summary>
        public void ServerDespawn()
        {
            if (!RequireServer()) return;
            NetworkObject.Despawn(false);   // it was placed in the scene, so it shouldn't be destroyed
        }

        /// <summary>
        /// Change state. The movement calls this on every machine; only the server's counts, and the others
        /// follow it (NetTick).
        /// </summary>
        private void Decide(ClaimantState next)
        {
            if (!IsServer) return;
            _netState.Value = next;
            Enter(next);
        }

        /// <summary>Every frame. Server: publish its place and the arms' jobs. Others: catch up with the server.</summary>
        private void NetTick()
        {
            if (IsServer)
            {
                // Only sent when they change. The place is in steps of 5 cm, so a hair's
                // difference in the maths doesn't count as a change.
                Vector3 steps = Place * 20f;
                _netPlace.Value = new Vector3(Mathf.Round(steps.x), Mathf.Round(steps.y), Mathf.Round(steps.z)) / 20f;
                _netJobs.Value = Jobs.Bits;
                _netSpeed.Value = Mathf.Round(Speed * 2f) / 2f;

                Vector3 offset = transform.position - Anchor;
                if (OnGround && Vector3.Distance(offset, _netOffset.Value) > 0.25f) _netOffset.Value = offset;
                return;
            }
            Place = _netPlace.Value;   // before the state: a leap needs to know where to land
            Prey = _netPrey.Value.TryGet(out NetworkObject prey) ? prey.GetComponent<CharacterRoot>() : null;
            if (State != _netState.Value) Enter(_netState.Value);
            Jobs = new ClaimantJobs { Bits = _netJobs.Value };
            Speed = _netSpeed.Value;
            if (WithVehicle || State == ClaimantState.Escaping) LeanToward(Anchor + _netOffset.Value);
        }

        /// <summary>What its position on the ground is measured from: the vehicle or, escaping, its den.</summary>
        private Vector3 Anchor => State == ClaimantState.Escaping ? den.position : Vehicle.position;

        /// <summary>Ease toward where the server has it. Too far out to ease (joined late): go straight there.</summary>
        private void LeanToward(Vector3 position)
        {
            Vector3 shift = Flat(position - transform.position);
            if (shift.magnitude < 10f) shift *= 1f - Mathf.Exp(-3f * Time.deltaTime);
            transform.position = Ground(transform.position + shift);
        }
    }
}