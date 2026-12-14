using Unity.Netcode;
using UnityEngine;
using Hotshot.Characters;
using Hotshot.Vehicles;
using Hotshot.World;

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
        private readonly NetworkVariable<NetworkObjectReference> _netMeal = new();
        private readonly NetworkVariable<bool> _netDragging = new(false);
        private readonly NetworkVariable<float> _netBiomass = new(0f);

        public override void OnNetworkSpawn()
        {
            if (TryGetComponent(out ClaimantMind mind)) mind.enabled = IsServer;   // only the server decides
            else Debug.LogError($"[ClaimantMotor] {name}: no ClaimantMind, so it won't want anything.", this);

            if (IsServer)
            {
                _netGoal.Value = Goal.Rounded();
                _netBiomass.Value = Biomass;
                // Only the tentacles its biomass has grown are there; the rest start Severed (ClaimantMass.Growth.cs).
                ClaimantJobs jobs = default;
                int grown = Profile.growth.Tentacles(Biomass, Profile.body.tentacleCount);
                for (int i = grown; i < ClaimantJobs.Most; i++) jobs[i] = ArmJob.Severed;
                Jobs = jobs;
                _netJobs.Value = Jobs.Bits;
                _netVehicle.Value = _vehicle != null ? new NetworkObjectReference(_vehicle.NetworkObject) : default;
            }
            else if (_netVehicle.Value.TryGet(out NetworkObject on)) _vehicle = on.GetComponent<Vehicle>();   // the others move it against their own copy
            Goal = _netGoal.Value;
            Situation = _netSituation.Value;   // joined late: whatever it's doing
            Begin();
        }

        public override void OnNetworkDespawn()
        {
            if (TryGetComponent(out ClaimantMind mind)) mind.enabled = false;
        }

        /// <summary>SERVER: tell the others what it's eating (only changes are sent).</summary>
        private void PublishMeal()
        {
            NetworkObjectReference meal = default;
            if (Meal != null && Meal.NetworkObject != null && Meal.NetworkObject.IsSpawned) meal = new NetworkObjectReference(Meal.NetworkObject);
            if (!meal.Equals(_netMeal.Value)) _netMeal.Value = meal;
            if (_netDragging.Value != Dragging) _netDragging.Value = Dragging;
        }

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
                _netBiomass.Value = Mathf.Round(Biomass * 10f) / 10f;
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
            Meal = _netMeal.Value.TryGet(out NetworkObject meal) ? meal.GetComponent<Organic>() : null;
            Dragging = _netDragging.Value;
        }
    }
}
