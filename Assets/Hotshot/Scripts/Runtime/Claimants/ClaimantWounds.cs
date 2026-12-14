using System;
using UnityEngine;
using Hotshot.Combat;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>
    /// What being shot does to it. Every hit counts against its total (the Health beside this). A hit on an arm
    /// also counts against that arm: at zero the arm comes off, which costs the total extra. It can grow back
    /// (ClaimantGrowth), with a fresh arm's health.
    ///
    /// How it feels about that is ClaimantFeelings, and what it does about it is up to its urges. Only the server ever hears about damage, so only the server's copy does anything.
    /// </summary>
    [RequireComponent(typeof(Health), typeof(ClaimantMass))]
    public sealed class ClaimantWounds : MonoBehaviour
    {
        [Header("Readout (changing these does nothing)")]
        [SerializeField] private float total;
        [SerializeField] private float[] arms;

        private Health _health;
        private ClaimantMass _body;
        private ClaimantMotor _motor;
        private ClaimantProfile _profile;

        /// <summary>SERVER: whoever this is shot it, for this much damage.</summary>
        public event Action<Transform, float> HurtBy;
        /// <summary>SERVER: an arm was hit, for this much damage.</summary>
        public event Action<int, float> ArmHurt;
        /// <summary>SERVER: an arm came off.</summary>
        public event Action<int> ArmLost;

        public float MaxHealth => _health.Max;
        /// <summary>Tentacles it has now: every one that isn't Severed (never grown, or cut off).</summary>
        public int ArmsLeft => _body.ArmCount - _motor.Jobs.Count(JobKind.Severed, _body.ArmCount);
        public bool IsDead => _health.IsDead;
        /// <summary>Little health left, or too few arms to hold on with. It never heals, so this is for good.</summary>
        public bool HasHadEnough => _health.Current < _health.Max * _profile.toughness.fleeBelow || ArmsLeft < 2;
        /// <summary>1 = unhurt, 0 = dead. Half of it is arms (next to how many its biomass should have), half is health.</summary>
        public float Fitness =>
            0.5f * Mathf.Min(1f, (float)ArmsLeft / _profile.growth.Tentacles(_motor.Biomass, _profile.build.count))
            + 0.5f * _health.Current / _health.Max;

        private void Awake()
        {
            _health = GetComponent<Health>();
            _body = GetComponent<ClaimantMass>();
            _motor = GetComponent<ClaimantMotor>();
            _profile = _motor.Profile;
            arms = new float[_body.ArmCount];
            for (int i = 0; i < arms.Length; i++) arms[i] = _profile.toughness.armHealth;
        }

        /// <summary>SERVER: this arm has grown back: it has a fresh arm's health.</summary>
        public void Regrown(int arm) => arms[arm] = _profile.toughness.armHealth;

        /// <summary>SERVER: how much health it can have now (it grows and shrinks with its biomass).</summary>
        public void SetMaxHealth(float max) => _health.ServerSetMax(max);

        private void OnEnable() => _health.Damaged += Hurt;
        private void OnDisable() => _health.Damaged -= Hurt;

        private void Update() => total = _health.Current;

        private void Hurt(DamageInfo damage)
        {
            HurtBy?.Invoke(damage.Attacker, damage.Amount);

            if (!_body.TryFindArm(damage.Hitbox, out int arm) || arms[arm] <= 0f) return;   // the body, or an arm already gone
            arms[arm] -= damage.Amount;
            if (arms[arm] > 0f)
            {
                ArmHurt?.Invoke(arm, damage.Amount);
                return;
            }

            arms[arm] = 0f;
            ArmLost?.Invoke(arm);

            // The extra it costs. This comes back through Hurt as a wound to the body.
            damage.Amount = _profile.toughness.severCost;
            damage.Hitbox = null;
            _health.ServerApplyDamage(damage);
        }
    }
}