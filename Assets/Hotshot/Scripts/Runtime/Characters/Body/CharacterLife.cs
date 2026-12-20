using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Combat;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>Where a character is between living and dead. Synced (server-written).</summary>
    public enum LifeState : byte { Alive, Downed, Dead }

    /// <summary>
    /// The synced life: the state, and the clocks the HUD needs (server time). Every field is written every time:
    /// Netcode reads into the copy a client already has, so a field left out would keep its old value.
    /// </summary>
    public struct LifeNet : INetworkSerializable, IEquatable<LifeNet>
    {
        public LifeState State;
        public double Until;          // downed, nobody reviving: bleeds out then. Dead (a player): respawns then
        public float BleedLeft;       // downed, being revived: what's left of the bleed-out, paused
        public bool Reviving;
        public ulong ReviverId;       // its NetworkObjectId
        public double ReviveStart;    // server time the revive began

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref State);
            serializer.SerializeValue(ref Until);
            serializer.SerializeValue(ref BleedLeft);
            serializer.SerializeValue(ref Reviving);
            serializer.SerializeValue(ref ReviverId);
            serializer.SerializeValue(ref ReviveStart);
        }

        public bool Equals(LifeNet o) => State == o.State && Until == o.Until && BleedLeft == o.BleedLeft &&
                                         Reviving == o.Reviving && ReviverId == o.ReviverId && ReviveStart == o.ReviveStart;
        public override bool Equals(object obj) => obj is LifeNet o && Equals(o);
        public override int GetHashCode() => HashCode.Combine(State, Until, Reviving, ReviverId);
    }

    /// <summary>
    /// Living, going down and dying: what happens when the character's Health runs out. The SERVER decides.
    ///
    ///   Alive ──out of health──▶ Downed ──revived──▶ Alive (with Revive Health)
    ///     │  (NPCs: straight to Dead)│
    ///     │                          └──bled out, finished off, nobody left to revive──▶ Dead
    ///     └──────────────────────────────────────────────────────────────────────────▶ Dead
    ///   Dead ──Respawn Delay (players)──▶ Alive at the PlayerSpawn, full health
    ///   Dead ──Corpse Time (NPCs)──▶ cleared away
    ///
    /// - Downed: pulled out of any seat (a driver's truck rolls on, a runaway), limp, kept down, look only. A teammate
    ///   holds Interact on them for Revive Time (CharacterRevive). Bleeding out pauses while someone revives them.
    ///   Shots do nothing more (health is already 0); `kill` finishes them.
    /// - Nobody left standing to revive (every player downed or dead, or playing alone): the downed die at once.
    /// - Alive and unhurt for Regen Delay: health comes back at Regen Rate.
    /// Put it beside the character's Health (on the Character prefab, so players and NPCs both have it).
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Health), typeof(CharacterRoot))]
    public sealed class CharacterLife : NetBehaviour
    {
        [Header("Going down (players)")]
        [Tooltip("How long a downed player lasts before they die (s), unless revived. Higher = more time to reach them.")]
        [Unit("s")][SerializeField, Min(1f)] private float bleedOutTime = 30f;
        [Tooltip("How long a teammate has to hold Interact on them to get them up (s).")]
        [Unit("s")][SerializeField, Min(0.1f)] private float reviveTime = 3f;
        [Tooltip("Health they get up with after a revive.")]
        [SerializeField, Min(1f)] private float reviveHealth = 30f;

        [Header("Dead")]
        [Tooltip("How long a dead player waits before coming back at the PlayerSpawn with full health (s).")]
        [Unit("s")][SerializeField, Min(0f)] private float respawnDelay = 5f;
        [Tooltip("How long an NPC's body stays before it's cleared away (s). Higher = bodies pile up; claimants can eat them meanwhile.")]
        [Unit("s")][SerializeField, Min(1f)] private float corpseTime = 60f;

        [Header("Healing")]
        [Tooltip("How long without being hurt before health starts coming back (s).")]
        [Unit("s")][SerializeField, Min(0f)] private float regenDelay = 6f;
        [Tooltip("How fast health comes back once it starts (health per second). 0 = no regeneration.")]
        [Unit("hp/s")][SerializeField, Min(0f)] private float regenRate = 5f;

        /// <summary>How far past the revive prompt's range (m) a reviver can drift before the revive stops.</summary>
        private const float ReviveSlack = 1f;

        private readonly NetworkVariable<LifeNet> _net = new(writePerm: NetworkVariableWritePermission.Server);

        private static readonly List<CharacterLife> s_spawned = new();

        private CharacterRoot _root;
        private Health _health;

        // ---- Server ----
        private LifeState _state;   // what _net says, kept here while it's being changed
        private float _stateSince;
        private float _bleedLeft;
        private float _lastHurt;
        private CharacterRoot _reviver;
        private float _reviveRange;
        private float _reviveDone;

        /// <summary>Every machine.</summary>
        public LifeState State => _net.Value.State;
        public bool IsAlive => State == LifeState.Alive;
        public bool IsDowned => State == LifeState.Downed;
        public bool IsDead => State == LifeState.Dead;

        /// <summary>Every spawned character that can die, players and NPCs (the HUD's teammate list).</summary>
        public static IReadOnlyList<CharacterLife> All => s_spawned;

        // ---- For the HUD, every machine (from the synced clocks) ----

        private double Now => NetworkManager != null ? NetworkManager.ServerTime.Time : 0d;

        public float BleedOutTime => bleedOutTime;
        public float ReviveTime => reviveTime;

        /// <summary>Downed: seconds before they bleed out (paused while being revived).</summary>
        public float BleedOutLeft => !IsDowned ? 0f
            : _net.Value.Reviving ? _net.Value.BleedLeft
            : Mathf.Max(0f, (float)(_net.Value.Until - Now));

        /// <summary>Downed: someone is reviving them.</summary>
        public bool BeingRevived => IsDowned && _net.Value.Reviving;

        /// <summary>Who's reviving them, or null.</summary>
        public CharacterRoot Reviver =>
            BeingRevived && NetworkManager != null &&
            NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(_net.Value.ReviverId, out NetworkObject who)
                ? who.GetComponent<CharacterRoot>() : null;

        /// <summary>0 to 1: how far the revive has got.</summary>
        public float ReviveProgress => BeingRevived ? Mathf.Clamp01((float)(Now - _net.Value.ReviveStart) / reviveTime) : 0f;

        /// <summary>Dead, a player: seconds before they come back.</summary>
        public float RespawnIn => IsDead && GoesDown ? Mathf.Max(0f, (float)(_net.Value.Until - Now)) : 0f;

        /// <summary>The character this is the life of.</summary>
        public CharacterRoot Root => _root;

        /// <summary>Players go down first; NPCs die outright.</summary>
        public bool GoesDown => _root.IsPlayerControlled;

        /// <summary>SERVER: it just died.</summary>
        public event Action Died;

        private void Awake()
        {
            _root = GetComponent<CharacterRoot>();
            _health = GetComponent<Health>();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => s_spawned.Clear();

        public override void OnNetworkSpawn()
        {
            s_spawned.Add(this);
            if (!IsServer) return;
            _health.Damaged += OnDamaged;
            _lastHurt = Time.time;
            if (_root.Ragdoll == null)
                Debug.LogError($"[CharacterLife] {name}: no CharacterRagdoll, so it can't fall when it goes down or dies: an " +
                               "NPC is just removed, a player keeps standing. Add one.", this);
        }

        public override void OnNetworkDespawn()
        {
            s_spawned.Remove(this);
            if (IsServer) _health.Damaged -= OnDamaged;
        }

        private void OnDamaged(DamageInfo damage)
        {
            _lastHurt = Time.time;
            if (IsAlive && _health.IsDead)
            {
                if (GoesDown) ServerGoDown();
                else ServerDie();
            }
        }

        // ============================================================
        // SERVER: EVERY FRAME
        // ============================================================

        private void Update()
        {
            if (!IsSpawned || !IsServer) return;
            float dt = Time.deltaTime;
            switch (_state)
            {
                case LifeState.Alive:
                    if (regenRate > 0f && Time.time - _lastHurt >= regenDelay && _health.Current < _health.Max)
                        _health.ServerHeal(regenRate * dt);
                    break;

                case LifeState.Downed:
                    if (_reviver != null && !ReviverStillThere()) ServerStopRevive(_reviver);
                    if (_reviver != null)
                    {
                        _reviveDone += dt;
                        if (_reviveDone >= reviveTime) ServerRevive();
                        break;
                    }
                    _bleedLeft -= dt;
                    bool lost = _root.Ragdoll != null && _root.Ragdoll.ServerOutOfWorld;
                    if (_bleedLeft <= 0f || lost || !AnyPlayerStanding()) ServerDie();
                    break;

                case LifeState.Dead:
                    float dead = Time.time - _stateSince;
                    if (GoesDown)
                    {
                        if (dead >= respawnDelay) ServerRespawn();
                    }
                    else if (_root.Ragdoll == null || _root.Ragdoll.ServerOutOfWorld || dead >= corpseTime)
                    {
                        NetworkObject.Despawn(true);
                    }
                    break;
            }
        }

        /// <summary>Someone who could still come and revive: a player who's alive (knocked over counts: they get up).</summary>
        private static bool AnyPlayerStanding()
        {
            foreach (CharacterLife life in s_spawned)
                if (life.IsSpawned && life.GoesDown && life.IsAlive) return true;
            return false;
        }

        // ============================================================
        // SERVER: CHANGES
        // ============================================================

        private void SetState(LifeState state)
        {
            _state = state;
            _stateSince = Time.time;
            Publish();
        }

        /// <summary>SERVER: the state and its clocks, for every machine.</summary>
        private void Publish()
        {
            double now = Now;
            _net.Value = new LifeNet
            {
                State = _state,
                Until = _state == LifeState.Downed ? now + _bleedLeft
                      : _state == LifeState.Dead && GoesDown ? now + respawnDelay
                      : 0d,
                BleedLeft = _bleedLeft,
                Reviving = _reviver != null,
                ReviverId = _reviver != null ? _reviver.NetworkObjectId : 0,
                ReviveStart = _reviver != null ? now - _reviveDone : 0d,
            };
        }

        /// <summary>SERVER: out of health, a player: down, waiting for a teammate.</summary>
        private void ServerGoDown()
        {
            ServerOutOfSeat();
            _bleedLeft = bleedOutTime;
            _reviver = null;
            SetState(LifeState.Downed);
            if (_root.Ragdoll != null) _root.Ragdoll.ServerKeepDown();
        }

        /// <summary>SERVER: dead now. Out of any seat first, then limp for good.</summary>
        private void ServerDie()
        {
            if (IsDead) return;
            ServerOutOfSeat();
            _reviver = null;
            SetState(LifeState.Dead);
            if (_root.Ragdoll != null) _root.Ragdoll.ServerDie();
            Died?.Invoke();
        }

        /// <summary>SERVER: up again where they lie, with Revive Health.</summary>
        private void ServerRevive()
        {
            _reviver = null;
            _health.ServerHeal(reviveHealth);
            _lastHurt = Time.time;
            SetState(LifeState.Alive);
            if (_root.Ragdoll != null) _root.Ragdoll.ServerRevive();
        }

        /// <summary>SERVER: back at the scene's PlayerSpawn, full health.</summary>
        private void ServerRespawn()
        {
            PlayerSpawn spawn = PlayerSpawn.Find();   // none: it has logged why; the origin, as when joining
            Vector3 at = spawn != null ? spawn.transform.position : Vector3.zero;

            _health.ServerHeal(_health.Max);
            _lastHurt = Time.time;
            SetState(LifeState.Alive);
            if (_root.Ragdoll != null) _root.Ragdoll.ServerRespawn(at);
            else if (_root.Movement != null) _root.Movement.ServerTeleport(at);
        }

        private void ServerOutOfSeat()
        {
            if (!_root.IsSeated) return;
            if (_root.Riding != null && _root.Riding.ServerPullOut(out _)) return;   // out through their door; a driver's truck runs away
            if (_root.SeatVehicle != null) _root.SeatVehicle.ServerExit(_root);
            else _root.ServerClearSeat();
        }

        // ============================================================
        // SERVER: REVIVING (CharacterRevive)
        // ============================================================

        /// <summary>SERVER: someone started holding Interact on us; they have to stay within range (m).</summary>
        public void ServerStartRevive(CharacterRoot reviver, float range)
        {
            if (!RequireServer() || !IsDowned || reviver == null) return;
            if (_reviver != null && _reviver != reviver) return;   // someone else is on it already
            _reviver = reviver;
            _reviveRange = range;
            _reviveDone = 0f;
            Publish();
        }

        /// <summary>SERVER: they let go (or looked away, or left).</summary>
        public void ServerStopRevive(CharacterRoot reviver)
        {
            if (!RequireServer() || _reviver != reviver) return;
            _reviver = null;
            _reviveDone = 0f;
            Publish();   // the bleed-out carries on from where it paused
        }

        private bool ReviverStillThere()
        {
            if (_reviver == null || !_reviver.IsSpawned) return false;
            if (_reviver.Life != null && !_reviver.Life.IsAlive) return false;
            if (_reviver.Ragdoll != null && _reviver.Ragdoll.IsDownSynced) return false;
            if (_reviver.IsSeated) return false;
            Vector3 body = _root.Ragdoll != null && _root.Ragdoll.Pelvis != null ? _root.Ragdoll.Pelvis.position : transform.position;
            return Vector3.Distance(_reviver.transform.position, body) <= _reviveRange + ReviveSlack;
        }

        // ============================================================
        // SERVER: CONSOLE
        // ============================================================

        /// <summary>
        /// SERVER, the console's kill: alive, as if shot to 0 (a player goes down, an NPC dies); downed, dead now.
        /// </summary>
        public void ServerDebugKill()
        {
            if (!RequireServer()) return;
            if (IsAlive) _health.ServerApplyDamage(new DamageInfo { Amount = _health.Current + 1f, Point = transform.position });
            else if (IsDowned) ServerDie();
        }

        /// <summary>SERVER: the downed get up now, the dead come back now. False if they're alive.</summary>
        public bool ServerDebugRevive()
        {
            if (!RequireServer()) return false;
            if (IsDowned) ServerRevive();
            else if (IsDead && GoesDown) ServerRespawn();
            else return false;
            return true;
        }

        // ============================================================
        // DEBUG (F3)
        // ============================================================

        /// <summary>The tag's word, or empty when alive.</summary>
        internal string DebugTag(out Color colour)
        {
            colour = State == LifeState.Dead ? DebugStyle.Bad : DebugStyle.Warn;
            return State switch
            {
                LifeState.Downed => IsServer ? (_reviver != null ? $"REVIVING {_reviveDone / reviveTime:0%}" : $"DOWNED {_bleedLeft:0}s") : "DOWNED",
                LifeState.Dead => "DEAD",
                _ => "",
            };
        }

        internal void DebugRows(DebugSheet sheet)
        {
            switch (State)
            {
                case LifeState.Alive:
                    float calm = Time.time - _lastHurt;
                    sheet.Row("Life", !IsServer ? "alive"
                                    : _health.Current >= _health.Max ? "alive, full"
                                    : calm >= regenDelay ? $"alive, healing {regenRate:0} hp/s"
                                    : $"alive, healing in {regenDelay - calm:0.0}s");
                    break;
                case LifeState.Downed:
                    if (!IsServer) { sheet.Row("Life", "DOWNED", DebugStyle.Warn); break; }
                    sheet.Row("Life", _reviver != null
                        ? $"DOWNED, {_reviver.name.Replace("(Clone)", "")} reviving {_reviveDone:0.0}/{reviveTime:0.0}s"
                        : $"DOWNED, bleeds out in {_bleedLeft:0.0}s", DebugStyle.Warn);
                    break;
                case LifeState.Dead:
                    float dead = Time.time - _stateSince;
                    sheet.Row("Life", !IsServer ? "DEAD"
                                    : GoesDown ? $"DEAD, respawns in {Mathf.Max(0f, respawnDelay - dead):0.0}s"
                                    : $"DEAD, cleared in {Mathf.Max(0f, corpseTime - dead):0}s", DebugStyle.Bad);
                    break;
            }
        }
    }
}
