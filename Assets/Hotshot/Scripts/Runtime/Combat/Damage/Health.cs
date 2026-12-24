using System;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.World;

namespace Hotshot.Combat
{
    public struct DamageInfo
    {
        public float Amount;
        public Vector3 Point;
        public Vector3 Direction;
        public ulong AttackerClientId;

        /// <summary>The part that was hit. Null if it wasn't one part in particular.</summary>
        public Hitbox Hitbox;

        /// <summary>The root of whoever fired. Null if nobody did.</summary>
        public Transform Attacker;

        /// <summary>It goes through the limb without cutting it off: it's about to be nailed (the Longinus).</summary>
        public bool SparesLimb;
    }

    /// <summary>
    /// SERVER-AUTHORITATIVE health. Put it on the same GameObject as the NetworkObject.
    /// Hitboxes are collected from children in Awake. Their order is the hierarchy order, which is
    /// the same on every machine for the same prefab, so an index is safe to send in an RPC.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Health : NetBehaviour, IElementHurt
    {
        [SerializeField, Min(1f)] private float maxHealth = 100f;
        [Tooltip("Turn off on the Player prefab to disable friendly fire")]
        [SerializeField] private bool damagedByPlayers = true;

        private readonly NetworkVariable<float> _current = new(
            0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private Hitbox[] _hitboxes;
        private Elements _elements;   // none: it can't freeze, so it's never brittle

        public float Max => maxHealth;
        /// <summary>Synced: right on every machine.</summary>
        public float Current => _current.Value;
        public bool IsDead => IsSpawned && _current.Value <= 0f;
        public bool DamagedByPlayers => damagedByPlayers;
        /// <summary>A person's own character, not an NPC. Every machine.</summary>
        public bool IsPlayer => NetworkObject != null && NetworkObject.IsPlayerObject;

        /// <summary>Server only.</summary>
        public event Action<DamageInfo> Damaged;
        /// <summary>All machines (driven by the NetworkVariable).</summary>
        public event Action Died;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake()
        {
            CollectHitboxes();
            _elements = GetComponent<Elements>();
        }

        /// <summary>
        /// Every Hitbox below, in hierarchy order (the same on every machine for the same prefab, so an index is safe to
        /// send). Again after hitboxes are made in code (CharacterRagdoll makes a character's in its Awake).
        /// </summary>
        public void CollectHitboxes()
        {
            _hitboxes = GetComponentsInChildren<Hitbox>(true);
            for (int i = 0; i < _hitboxes.Length; i++)
                _hitboxes[i].Bind(this, i);
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer) _current.Value = maxHealth;
            _current.OnValueChanged += OnHealthChanged;
        }

        public override void OnNetworkDespawn() => _current.OnValueChanged -= OnHealthChanged;

        private void OnHealthChanged(float previous, float current)
        {
            if (previous > 0f && current <= 0f) Died?.Invoke();
        }

        // ============================================================
        // API
        // ============================================================

        public bool TryGetHitbox(int index, out Hitbox hitbox)
        {
            hitbox = index >= 0 && index < _hitboxes.Length ? _hitboxes[index] : null;
            return hitbox != null;
        }

        /// <summary>The one nearest this point (world), or null if it has none.</summary>
        public Hitbox NearestHitbox(Vector3 point)
        {
            Hitbox nearest = null;
            float best = float.MaxValue;
            foreach (Hitbox one in _hitboxes)
            {
                if (one == null || !one.gameObject.activeInHierarchy) continue;
                float distance = (one.Collider.bounds.ClosestPoint(point) - point).sqrMagnitude +
                                 1e-3f * (one.Collider.bounds.center - point).sqrMagnitude;   // inside several: the one it's deepest in
                if (distance >= best) continue;
                best = distance;
                nearest = one;
            }
            return nearest;
        }

        /// <summary>
        /// SERVER: a new maximum, for something that grows and shrinks. Current health moves by the same amount, but
        /// never below 1: shrinking doesn't kill. Max isn't synced: other machines keep the prefab's (only Current is).
        /// </summary>
        public void ServerSetMax(float max)
        {
            if (!RequireServer()) return;
            max = Mathf.Max(1f, max);
            float change = max - maxHealth;
            maxHealth = max;
            if (!IsDead && !Mathf.Approximately(change, 0f))
                _current.Value = Mathf.Clamp(_current.Value + change, 1f, maxHealth);
        }

        /// <summary>SERVER: health back, up to the maximum. Works from 0 too (a revive, a respawn).</summary>
        public void ServerHeal(float amount)
        {
            if (!RequireServer() || amount <= 0f) return;
            _current.Value = Mathf.Min(maxHealth, _current.Value + amount);
        }

        /// <summary>
        /// SERVER: take damage. Logs an error if called anywhere else. Frozen things are brittle: they take more, and one
        /// killed by it shatters (Elements.Ice.cs). Damaged gets what it really took.
        /// </summary>
        public void ServerApplyDamage(DamageInfo info)
        {
            if (!RequireServer()) return;
            if (IsDead || info.Amount <= 0f) return;
            float brittle = _elements != null ? _elements.Brittle : 1f;
            info.Amount *= brittle;
            if (brittle > 1f && info.Amount >= _current.Value) _elements.ServerShatter();   // before it dies: it dies loose
            _current.Value = Mathf.Max(0f, _current.Value - info.Amount);
            Damaged?.Invoke(info);
        }

        /// <summary>SERVER: fire (Elements).</summary>
        void IElementHurt.ServerElementHurt(float amount, Vector3 point, ulong attackerClientId, Transform attacker) =>
            ServerApplyDamage(new DamageInfo
            {
                Amount = amount,
                Point = point,
                Direction = Vector3.zero,   // no way through: it leaves no bullet hole in the truck
                AttackerClientId = attackerClientId,
                Attacker = attacker,
            });
    }
}
