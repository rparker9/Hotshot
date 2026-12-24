using Unity.Netcode;
using UnityEngine;
using Hotshot.Actors;
using Hotshot.Characters;
using Hotshot.Core;
using Hotshot.Vehicles;

namespace Hotshot.Claimants
{
    /// <summary>
    /// The network side of ClaimantMotor: the server's decisions (situation, goal, every tentacle's job, how fast it can
    /// go, who it's after, the vehicle it hunts). The body syncs itself (ClaimantMass.Net.cs). ClaimantMotor.cs is the rest.
    /// </summary>
    public sealed partial class ClaimantMotor
    {
        private readonly NetworkVariable<ClaimantSituation> _netSituation = new(ClaimantSituation.Ground);
        private readonly NetworkVariable<ClaimantGoal> _netGoal = new();
        private readonly NetworkVariable<ulong> _netJobs = new(0ul);
        private readonly NetworkVariable<float> _netSpeed = new(0f);
        private readonly NetworkVariable<NetworkObjectReference> _netPrey = new();
        private readonly NetworkVariable<NetworkObjectReference> _netVehicle = new();
        private readonly NetworkVariable<ClaimantMood> _netMood = new();

        /// <summary>What it's up to, for its looks. Every machine; the server's mind writes it (ServerSetMood).</summary>
        public ClaimantMood Mood => _netMood.Value;

        /// <summary>SERVER: what it's up to now. Only sent when it changes.</summary>
        public void ServerSetMood(ClaimantMood mood)
        {
            if (IsServer && !_netMood.Value.Equals(mood)) _netMood.Value = mood;
        }

        public override void OnNetworkSpawn()
        {
            if (TryGetComponent(out ClaimantMind mind)) mind.enabled = IsServer;   // only the server decides
            else Debug.LogError($"[ClaimantMotor] {name}: no ClaimantMind, so it won't want anything.", this);

            if (IsServer)
            {
                _netGoal.Value = Goal.Rounded();
                // Only the tentacles its biomass has grown are there; the rest start Severed (ClaimantMass.Growth.cs).
                ClaimantJobs jobs = default;
                int grown = Profile.growth.Tentacles(_biomass.Amount, Profile.body.tentacleCount);
                for (int i = grown; i < ClaimantJobs.Most; i++) jobs[i] = TentacleJob.Severed;
                Jobs = jobs;
                _netJobs.Value = Jobs.Bits;
                _netVehicle.Value = _vehicle != null ? new NetworkObjectReference(_vehicle.NetworkObject) : default;
            }
            else if (_netVehicle.Value.TryGet(out NetworkObject on)) _vehicle = on.GetComponent<Vehicle>();   // the others move it against their own copy
            Goal = _netGoal.Value;
            Situation = _netSituation.Value;   // joined late: whatever it's doing
            Begin();
            _debug = new ClaimantDebugSubject(this);
            DebugSubjects.Add(this, _debug);   // the debug overlay (F3)
            ActorRegistry.Add(this);           // what AI can see
        }

        public override void OnNetworkDespawn()
        {
            if (TryGetComponent(out ClaimantMind mind)) mind.enabled = false;
            DebugSubjects.Remove(_debug);
            ActorRegistry.Remove(this);
        }

        private ClaimantDebugSubject _debug;

        /// <summary>SERVER: go after this person. Null: no one.</summary>
        public void ServerSetPrey(CharacterRoot prey)
        {
            if (!RequireServer() || prey == Prey) return;
            Prey = prey;
            _netPrey.Value = prey != null ? new NetworkObjectReference(prey.NetworkObject) : default;
        }

        /// <summary>SERVER: its situation changed.</summary>
        private void Decide(ClaimantSituation next)
        {
            if (!IsServer) return;
            Situation = _netSituation.Value = next;
            SituationTime = 0f;
        }

        /// <summary>Every frame. Server: publish its decisions (only changes are sent). Others: take them.</summary>
        private void NetTick()
        {
            if (IsServer)
            {
                _netGoal.Value = Goal.Rounded();
                _netJobs.Value = Jobs.Bits;
                _netSpeed.Value = Mathf.Round(Speed * 2f) / 2f;
                return;
            }
            Goal = _netGoal.Value;
            Prey = _netPrey.Value.TryGet(out NetworkObject prey) ? prey.GetComponent<CharacterRoot>() : null;
            if (Situation != _netSituation.Value)
            {
                Situation = _netSituation.Value;
                SituationTime = 0f;
            }
            Jobs = new ClaimantJobs { Bits = _netJobs.Value };
            Speed = _netSpeed.Value;
        }
    }
}
