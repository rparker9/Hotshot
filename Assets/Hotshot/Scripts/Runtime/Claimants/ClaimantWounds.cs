using System;
using UnityEngine;
using Hotshot.Combat;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>
    /// What being shot does to it. Every hit counts against its total (the Health beside this). A hit on an arm
    /// also counts against that arm: at zero the arm comes off for good, which costs the total extra.
    ///
    /// Losing health quickly frightens it, and the fright wears off. ClaimantMind decides what it does about any
    /// of this. Only the server ever hears about damage, so only the server's copy does anything.
    /// </summary>
    [RequireComponent(typeof(Health), typeof(ClaimantBody))]
    public sealed class ClaimantWounds : MonoBehaviour
    {
        [Tooltip("How much damage one arm takes before it comes off.")]
        [SerializeField, Min(1f)] private float armHealth = 120f;
        [Tooltip("Extra damage to its total health when an arm comes off.")]
        [SerializeField, Min(0f)] private float severCost = 60f;

        [Tooltip("Below this share of its health it gives up and flees for good.")]
        [SerializeField, Range(0f, 1f)] private float fleeBelow = 0.25f;

        [Header("Fear (1 = it falls back)")]
        [Tooltip("How much losing health frightens it. 4 = losing a quarter of its health at once is enough to make it fall back.")]
        [SerializeField, Min(0f)] private float fearfulness = 4f;
        [Tooltip("How long a full fright takes to wear off.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float calmDownTime = 7f;

        [Header("Readout (changing these does nothing)")]
        [SerializeField] private float total;
        [SerializeField] private float[] arms;
        [SerializeField] private float fear;

        private Health _health;
        private ClaimantBody _body;

        /// <summary>SERVER: whoever this is shot it, for this much damage.</summary>
        public event Action<Transform, float> HurtBy;
        /// <summary>SERVER: an arm was hit, for this much damage.</summary>
        public event Action<int, float> ArmHurt;
        /// <summary>SERVER: an arm came off.</summary>
        public event Action<int> ArmLost;

        /// <summary>0 = calm, 1 = terrified.</summary>
        public float Fear => fear;
        public int ArmsLeft { get; private set; }
        public bool IsDead => _health.IsDead;
        /// <summary>Little health left, or too few arms to hold on with. It never heals, so this is for good.</summary>
        public bool HasHadEnough => _health.Current < _health.Max * fleeBelow || ArmsLeft < 2;
        /// <summary>1 = unhurt, 0 = dead. Half of it is arms, half is health.</summary>
        public float Fitness => 0.5f * ArmsLeft / arms.Length + 0.5f * _health.Current / _health.Max;

        private void Awake()
        {
            _health = GetComponent<Health>();
            _body = GetComponent<ClaimantBody>();
            ArmsLeft = _body.ArmCount;
            arms = new float[ArmsLeft];
            for (int i = 0; i < arms.Length; i++) arms[i] = armHealth;
        }

        private void OnEnable() => _health.Damaged += Hurt;
        private void OnDisable() => _health.Damaged -= Hurt;

        private void Update()
        {
            fear = Mathf.MoveTowards(fear, 0f, Time.deltaTime / calmDownTime);
            total = _health.Current;
        }

        private void Hurt(DamageInfo damage)
        {
            fear = Mathf.Min(1f, fear + fearfulness * damage.Amount / _health.Max);
            HurtBy?.Invoke(damage.Attacker, damage.Amount);

            if (!_body.TryFindArm(damage.Hitbox, out int arm) || arms[arm] <= 0f) return;   // the body, or an arm already gone
            arms[arm] -= damage.Amount;
            if (arms[arm] > 0f)
            {
                ArmHurt?.Invoke(arm, damage.Amount);
                return;
            }

            arms[arm] = 0f;
            ArmsLeft--;
            ArmLost?.Invoke(arm);

            // The extra it costs. This comes back through Hurt as a wound to the body.
            damage.Amount = severCost;
            damage.Hitbox = null;
            _health.ServerApplyDamage(damage);
        }
    }
}