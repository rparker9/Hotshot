using Unity.Netcode;
using UnityEngine;
using Hotshot.Combat;
using Hotshot.Core;
using Hotshot.Interaction;

namespace Hotshot.Characters
{
    /// <summary>
    /// A character (player or NPC) in the debug overlay (F3). CharacterRoot registers one when it spawns, on every
    /// machine.
    ///  - Tag: who it is (you, client N, NPC), down or getting up, health: you DOWN 1.2s  85 hp.
    ///  - Sheet: what it's doing (on foot, seated, sprinting), health, what it holds and how heavy, its gun, its
    ///    ragdoll (phase, network, this machine's part, anything wrong). Actions (host): Knock down, Refill ammo,
    ///    All forms.
    ///  - Console target (IConsoleTarget): type player or npc. Kill goes through their health; players can't be removed.
    /// </summary>
    public sealed class CharacterDebugSubject : IConsoleTarget
    {
        private const float LowHealth = 0.3f;   // share of max: the tag turns red

        private readonly CharacterRoot _root;
        private readonly CharacterRagdoll _ragdoll;
        private readonly Health _health;
        private readonly CharacterLoadout _loadout;
        private readonly CharacterWeaponPose _pose;

        public CharacterDebugSubject(CharacterRoot root)
        {
            _root = root;
            _ragdoll = root.GetComponent<CharacterRagdoll>();
            _health = root.GetComponent<Health>();
            _loadout = root.GetComponent<CharacterLoadout>();
            _pose = root.GetComponent<CharacterWeaponPose>();
        }

        public string DebugKind => "Characters";
        public string DebugName => $"{_root.name.Replace("(Clone)", "")} ({Who})";
        public bool DebugAlive => _root != null && _root.IsSpawned;

        public Vector3 DebugAnchor =>
            _ragdoll != null && _ragdoll.IsDown && _ragdoll.Pelvis != null
                ? _ragdoll.Pelvis.position + Vector3.up * 0.9f
                : _root.transform.position + Vector3.up * 2.2f;

        public bool DebugIsPart(Transform part) => _ragdoll != null && _ragdoll.IsPhysicsBone(part);
        public bool DebugIsViewer => _root.IsLocal;

        private string Who => _root.IsLocal ? "you" : !_root.IsPlayerControlled ? "NPC" : $"client {_root.OwnerClientId}";

        // ============================================================
        // TAG
        // ============================================================

        public void DebugTag(DebugTag tag)
        {
            Color colour = DebugStyle.Text;
            string state = _root.Life != null ? _root.Life.DebugTag(out colour) : "";
            if (state.Length == 0 && _ragdoll != null) state = _ragdoll.DebugPhase(out colour);
            if (state.Length == 0 && _root.IsSeated)
            {
                state = $"seat {_root.SeatIndex}";
                colour = DebugStyle.Vehicle;
            }
            if (state.Length == 0) colour = DebugStyle.Text;

            string health = "";
            if (_health != null)
            {
                health = $"  {_health.Current:0} hp";
                if (state.Length == 0 && _health.Current < _health.Max * LowHealth) colour = DebugStyle.Bad;
            }
            tag.Set($"{Who}{(state.Length > 0 ? " " + state : "")}{health}", colour);
        }

        // ============================================================
        // SHEET
        // ============================================================

        public void DebugSheet(DebugSheet sheet)
        {
            sheet.Status(Doing(), _root.IsSeated ? DebugStyle.Vehicle : DebugStyle.Text);

            sheet.Section("Body");
            if (_health != null)
                sheet.Bar("Health", _health.Current, _health.Max, $"{_health.Current:0} / {_health.Max:0}",
                          _health.Current < _health.Max * LowHealth ? DebugStyle.Bad : DebugStyle.Ok);
            if (_root.Life != null) _root.Life.DebugRows(sheet);
            if (_root.Sightline != null) _root.Sightline.DebugRows(sheet);
            if (_root.TryGetComponent(out Hotshot.World.Elements elements)) elements.DebugRows(sheet);
            HeldRows(sheet);

            if (_loadout != null)
            {
                sheet.Section("Gun");
                WeaponDefinition weapon = _loadout.InHandWeapon;
                sheet.Row("In hand", weapon != null ? weapon.name : "holstered");
                if (weapon != null && _root.Shooting != null && weapon.firing.SpinsUp)
                    sheet.Row("Spin", $"{_root.Shooting.Spin * 100f:0}%  ({1f / weapon.firing.IntervalAt(_root.Shooting.Spin):0.0} shots/s)");
                if (_root.Shooting != null && _root.Shooting.IsCharging)
                    sheet.Row("Charge", $"{_root.Shooting.Charge * 100f:0}%" + (_root.Shooting.ChargeStrain > 0f ? $"  straining {_root.Shooting.ChargeStrain * 100f:0}%" : ""));
                if (weapon != null) sheet.Row("Ammo", $"{_loadout.Ammo(_loadout.InHand)}");
                KickRows(sheet);
            }

            if (_ragdoll != null)
            {
                sheet.Section("Ragdoll");
                _ragdoll.DebugRows(sheet);
            }

            sheet.Button("Knock down", () => KnockDown(), hostOnly: true);
            if (_loadout != null)
            {
                sheet.Button("Refill ammo", _loadout.ServerRefill, hostOnly: true);
                sheet.Button("All forms", _loadout.ServerUnlockAll, hostOnly: true);
            }
        }

        /// <summary>The held gun's kick right now (this machine's springs), and your camera's jolt (yours only).</summary>
        private void KickRows(DebugSheet sheet)
        {
            if (_pose != null)
            {
                Vector3 turn = _pose.KickTurn;
                sheet.Row("Kick", $"up {turn.x:0.0}°  right {turn.y:0.0}°  roll {turn.z:0.0}°  back {_pose.KickBack * 100f:0.0} cm");
            }

            ICharacterView view = _root.IsLocal ? _root.View : null;
            if (view != null && view.ViewTransform != null)
                sheet.Row("Jolt", $"{Quaternion.Angle(view.ViewTransform.rotation, view.AimView.rotation):0.00}° (shots ignore it)");
        }

        private string Doing()
        {
            if (_root.IsSeated) return $"Seated, seat {_root.SeatIndex}";
            string doing = !_root.IsGrounded ? (_root.IsJumping ? "Jumping" : "In the air")
                         : _root.IsSprinting ? "Sprinting"
                         : _root.IsCrouching ? "Crouching"
                         : "On foot";
            return doing;
        }

        private void HeldRows(DebugSheet sheet)
        {
            if (!_root.IsHolding)
            {
                sheet.Row("Holding", "nothing");
                return;
            }
            var held = _root.Held;
            var pickup = held.GetComponent<Pickup>();
            sheet.Row("Holding", held.name.Replace("(Clone)", ""));
            if (pickup != null)
                sheet.Bar("Load", pickup.Load, 1f, $"{pickup.Load * 100f:0}% of strength",
                          pickup.Load > 0.9f ? DebugStyle.Bad : pickup.Load > 0.6f ? DebugStyle.Warn : DebugStyle.Ok);
        }

        // ============================================================
        // CONSOLE (host)
        // ============================================================

        public string TargetType => _root.IsPlayerControlled ? ConsoleTypes.Player : ConsoleTypes.Npc;
        public NetworkObject TargetObject => _root.NetworkObject;
        public Vector3 TargetPosition => _root.transform.position;

        /// <summary>3 m in front of it, where it faces.</summary>
        public Vector3 TargetArrival => _root.transform.position + _root.BodyRotation * Vector3.forward * 3f + Vector3.up * 0.1f;

        public TargetResult Remove()
        {
            if (_root.IsPlayerControlled) return TargetResult.Skip("players can't be removed");
            _root.NetworkObject.Despawn(true);
            return TargetResult.Did("removed");
        }

        /// <summary>As if shot to 0 (a player goes down, an NPC dies); someone downed is finished off.</summary>
        public TargetResult Kill()
        {
            if (_health == null) return TargetResult.Skip("no Health");
            if (_root.Life == null) return TargetResult.Skip("no CharacterLife, so they can't die");
            if (_root.Life.IsDead) return TargetResult.Skip("already dead");
            _root.Life.ServerDebugKill();
            return TargetResult.Did(_root.Life.IsDowned ? "downed" : "killed");
        }

        /// <summary>The downed get up, the dead come back at the spawn.</summary>
        public TargetResult Revive()
        {
            if (_root.Life == null) return TargetResult.Skip("no CharacterLife");
            if (_root.Life.IsDead && !_root.Life.GoesDown) return TargetResult.Skip("NPCs stay dead");
            return _root.Life.ServerDebugRevive() ? TargetResult.Did(_root.Life.IsAlive ? "revived" : "respawned")
                                                  : TargetResult.Skip("alive");
        }

        public TargetResult KnockDown()
        {
            if (_ragdoll == null) return TargetResult.Skip("no CharacterRagdoll");
            if (_root.IsSeated) return TargetResult.Skip("seated");
            if (_ragdoll.IsDead) return TargetResult.Skip("dead");
            if (_ragdoll.IsDown) return TargetResult.Skip("already down");
            _ragdoll.ServerDebugKnockDown();
            return TargetResult.Did("knocked down");
        }

        public TargetResult Stun(float seconds)
        {
            if (_ragdoll == null) return TargetResult.Skip("no CharacterRagdoll");
            if (_root.IsSeated) return TargetResult.Skip("seated; stun the vehicle");
            if (_ragdoll.IsDead) return TargetResult.Skip("dead");
            _ragdoll.ServerStun(seconds);
            return TargetResult.Did("stunned");
        }

        public TargetResult Teleport(Vector3 to)
        {
            if (_ragdoll != null && _ragdoll.IsDown) return TargetResult.Skip(_ragdoll.IsDead ? "dead" : "knocked down");
            if (_root.Movement == null) return TargetResult.Skip("no CharacterMovement");
            if (_root.IsSeated)
            {
                if (_root.SeatVehicle != null) _root.SeatVehicle.ServerExit(_root);   // out first; the move waits for it
                else _root.ServerClearSeat();
            }
            _root.Movement.ServerTeleport(to);
            return TargetResult.Did("moved");
        }

        public TargetResult Flip() => TargetResult.Skip("not a vehicle");

        public TargetResult Give(string what)
        {
            if (_loadout == null) return TargetResult.Skip("no CharacterLoadout");
            if (what == "ammo")
            {
                _loadout.ServerRefill();
                return TargetResult.Did("refilled ammo for");
            }
            _loadout.ServerUnlockAll();
            return TargetResult.Did("unlocked every form for");
        }

        // ============================================================
        // LINES
        // ============================================================

        public void DebugLines(DebugLines lines) { }
    }
}
