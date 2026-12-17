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
    /// </summary>
    public sealed class CharacterDebugSubject : IDebugSubject
    {
        private const float LowHealth = 0.3f;   // share of max: the tag turns red

        private readonly CharacterRoot _root;
        private readonly CharacterRagdoll _ragdoll;
        private readonly Health _health;
        private readonly CharacterLoadout _loadout;

        public CharacterDebugSubject(CharacterRoot root)
        {
            _root = root;
            _ragdoll = root.GetComponent<CharacterRagdoll>();
            _health = root.GetComponent<Health>();
            _loadout = root.GetComponent<CharacterLoadout>();
        }

        public string DebugKind => "Characters";
        public string DebugName => $"{_root.name.Replace("(Clone)", "")} ({Who})";
        public bool DebugAlive => _root != null && _root.IsSpawned;

        public Vector3 DebugAnchor =>
            _ragdoll != null && _ragdoll.IsDown && _ragdoll.Pelvis != null
                ? _ragdoll.Pelvis.position + Vector3.up * 0.9f
                : _root.transform.position + Vector3.up * 2.2f;

        private string Who => _root.IsLocal ? "you" : !_root.IsPlayerControlled ? "NPC" : $"client {_root.OwnerClientId}";

        // ============================================================
        // TAG
        // ============================================================

        public void DebugTag(DebugTag tag)
        {
            Color colour = DebugStyle.Text;
            string state = _ragdoll != null ? _ragdoll.DebugPhase(out colour) : "";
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
            HeldRows(sheet);

            if (_loadout != null)
            {
                sheet.Section("Gun");
                WeaponDefinition weapon = _loadout.InHandWeapon;
                sheet.Row("In hand", weapon != null ? weapon.name : "holstered");
                if (weapon != null) sheet.Row("Ammo", $"{_loadout.Ammo(_loadout.InHand)}");
            }

            if (_ragdoll != null)
            {
                sheet.Section("Ragdoll");
                _ragdoll.DebugRows(sheet);
            }

            sheet.Button("Knock down", KnockDown, hostOnly: true);
            if (_loadout != null)
            {
                sheet.Button("Refill ammo", _loadout.ServerRefill, hostOnly: true);
                sheet.Button("All forms", _loadout.ServerUnlockAll, hostOnly: true);
            }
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

        private void KnockDown()
        {
            if (_ragdoll == null || _ragdoll.IsDown || _root.IsSeated) return;
            Vector3 forward = Vector3.ProjectOnPlane(_root.transform.forward, Vector3.up).normalized;
            Vector3 launch = -forward * 4f + Vector3.up * 3f;   // knocked back off its feet
            _ragdoll.ServerKnockDown(launch, _root.transform.position, Vector3.ProjectOnPlane(launch, Vector3.up));
        }

        // ============================================================
        // LINES
        // ============================================================

        public void DebugLines(DebugLines lines) { }
    }
}
