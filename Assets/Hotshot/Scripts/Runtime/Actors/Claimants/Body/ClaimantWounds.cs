using System;
using UnityEngine;
using Hotshot.Combat;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>
    /// What being shot does to it. Every hit counts against its total (the Health beside this). A hit on an tentacle
    /// also counts against that tentacle: at zero the tentacle comes off, which costs the total extra. It can grow back
    /// (ClaimantGrowth), with a fresh tentacle's health.
    ///
    /// How it feels about that is ClaimantFeelings, and what it does about it is up to its urges. Only the server ever hears about damage, so only the server's copy does anything.
    /// </summary>
    [RequireComponent(typeof(Health), typeof(ClaimantMass))]
    public sealed class ClaimantWounds : MonoBehaviour
    {
        [Header("Readout (changing these does nothing)")]
        [SerializeField] private float total;
        [SerializeField] private float[] tentacles;

        private Health _health;
        private ClaimantMass _body;
        private ClaimantMotor _motor;
        private ClaimantBiomass _biomass;
        private ClaimantProfile _profile;

        /// <summary>SERVER: whoever this is shot it, for this much damage.</summary>
        public event Action<Transform, float> HurtBy;
        /// <summary>SERVER: an tentacle was hit, for this much damage.</summary>
        public event Action<int, float> TentacleHurt;
        /// <summary>SERVER: an tentacle came off.</summary>
        public event Action<int> TentacleLost;

        public float MaxHealth => _health.Max;
        /// <summary>Tentacles it has now: every one that isn't Severed (never grown, or cut off).</summary>
        public int TentaclesLeft => _body.TentacleSlots - _motor.Jobs.Count(JobKind.Severed, _body.TentacleSlots);
        public bool IsDead => _health.IsDead;
        /// <summary>1 = unhurt, 0 = dead. Half of it is tentacles (next to how many its biomass should have), half is health.</summary>
        public float Fitness =>
            0.5f * Mathf.Min(1f, (float)TentaclesLeft / _profile.growth.Tentacles(_biomass.Amount, _profile.body.tentacleCount))
            + 0.5f * _health.Current / _health.Max;

        private void Awake()
        {
            _health = GetComponent<Health>();
            _body = GetComponent<ClaimantMass>();
            _motor = GetComponent<ClaimantMotor>();
            _biomass = GetComponent<ClaimantBiomass>();
            _profile = _motor.Profile;
            tentacles = new float[_body.TentacleSlots];
            for (int i = 0; i < tentacles.Length; i++) tentacles[i] = _profile.wounds.tentacleHealth;
        }

        /// <summary>SERVER: this tentacle has grown back: it has a fresh tentacle's health.</summary>
        public void Regrown(int tentacle) => tentacles[tentacle] = _profile.wounds.tentacleHealth;

        /// <summary>SERVER: how much health it can have now (it grows and shrinks with its biomass).</summary>
        public void SetMaxHealth(float max) => _health.ServerSetMax(max);

        private void OnEnable()
        {
            _health.Damaged += Hurt;
            _body.Ripped += Rip;
        }

        private void OnDisable()
        {
            _health.Damaged -= Hurt;
            _body.Ripped -= Rip;
        }

        private void Update() => total = _health.Current;

        private void Hurt(DamageInfo damage)
        {
            HurtBy?.Invoke(damage.Attacker, damage.Amount);

            if (!_body.TryFindTentacle(damage.Hitbox, out int tentacle) || tentacles[tentacle] <= 0f) return;   // the body, or an tentacle already gone
            if (damage.SparesLimb) return;   // it's about to be nailed down
            tentacles[tentacle] -= damage.Amount;
            if (tentacles[tentacle] > 0f)
            {
                TentacleHurt?.Invoke(tentacle, damage.Amount);
                return;
            }

            Lose(tentacle, damage);
        }

        /// <summary>It tore off one that was nailed down.</summary>
        private void Rip(int tentacle) => Lose(tentacle, new DamageInfo
        {
            Point = _body.transform.position,
            Direction = Vector3.down,
            AttackerClientId = Hotshot.Vehicles.VehicleDamage.NoAttacker,
        });

        private void Lose(int tentacle, DamageInfo damage)
        {
            tentacles[tentacle] = 0f;
            TentacleLost?.Invoke(tentacle);

            // The extra it costs. This comes back through Hurt as a wound to the body.
            damage.Amount = _profile.wounds.severDamageToBody;
            damage.Hitbox = null;
            _health.ServerApplyDamage(damage);
        }
    }
}