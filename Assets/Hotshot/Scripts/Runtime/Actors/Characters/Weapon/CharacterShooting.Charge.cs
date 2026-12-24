using Unity.Netcode;
using UnityEngine;
using Hotshot.Combat;

namespace Hotshot.Characters
{
    /// <summary>
    /// Guns that charge while the trigger is held and fire when it's let go (FiringSettings.chargeTime: Havoc).
    /// The OWNER says when it's charging (synced); every machine counts how far along it is, for the looks. It only charges as
    /// far as the pool can pay for. Held too long at full (Overload), it goes off in the hands. Putting the gun away,
    /// switching or going down drops the charge, and costs nothing.
    /// The SERVER goes by its own count: a shot can't claim more than the time it was held.
    /// </summary>
    public sealed partial class CharacterShooting
    {
        private const float ChargeSlack = 0.3f;      // s: the charge starts and ends a little unevenly on the server
        private const float ChargeRemembered = 0.5f; // s after it ends, for the shot to arrive
        private const float FullShake = 0.4f;        // the shake as it reaches full, as a share of all of it (straining)
        private const float TapStrength = 0.35f;     // a tap's kick, as a share of a full charge's

        private readonly NetworkVariable<bool> _charging = new(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        private bool _isCharging;           // as this machine sees it
        private float _chargeStart;
        private float _chargeEnd = float.NegativeInfinity, _chargeHeld;   // the last one: when it ended, how long it was held
        private WeaponDefinition _chargeWeapon;   // owner
        private int _chargeHand;                  // owner

        /// <summary>Every machine: the trigger is held on a gun that charges.</summary>
        public bool IsCharging => _isCharging && Weapon != null && Weapon.firing.Charges;

        /// <summary>Every machine: how charged it is, 0 to 1.</summary>
        public float Charge => !IsCharging ? 0f
            : Mathf.Min(1f, (Time.time - _chargeStart) / Weapon.firing.chargeTime, Weapon.firing.ChargeFor(Ammo));

        /// <summary>Every machine: held at full, 0 to 1. At 1 it goes off in the hands.</summary>
        public float ChargeStrain => Charge < 1f || Weapon.firing.overload <= 0f ? 0f
            : Mathf.Clamp01((Time.time - _chargeStart - Weapon.firing.chargeTime) / Weapon.firing.overload);

        /// <summary>Every machine: how hard the gun shakes with the charge, 0 to 1.</summary>
        public float ChargeShake
        {
            get
            {
                float strain = ChargeStrain;
                return strain > 0f ? Mathf.Lerp(0.75f, 1f, strain) : Charge * FullShake;
            }
        }

        /// <summary>The last shot's charge, 0 to 1 (always 1 for a gun that doesn't charge), set just before Fired.</summary>
        public float ShotCharge { get; private set; } = 1f;
        /// <summary>How hard the last shot kicks, as a share of the form's Recoil, Punch and Kick.</summary>
        public float ShotStrength => Mathf.Lerp(TapStrength, 1f, ShotCharge);

        // ============================================================
        // OWNER
        // ============================================================

        private void BeginCharge(int hand)
        {
            _chargeWeapon = Weapon;
            _chargeHand = hand;
            _isCharging = true;
            _chargeStart = Time.time;
            _charging.Value = true;
        }

        private void EndCharge()
        {
            _isCharging = false;
            _chargeEnd = Time.time;
            _chargeHeld = Time.time - _chargeStart;
            _charging.Value = false;
            _semiAutoLatched = true;   // the next one needs a new pull
        }

        /// <summary>OWNER, every frame: hold it, let it go, or lose it. True while there's a charge, and as it ends.</summary>
        private bool TickCharge()
        {
            if (!_isCharging) return false;
            bool down = _player.Ragdoll != null && _player.Ragdoll.IsDownSynced;
            if (Weapon != _chargeWeapon || _loadout.InHand != _chargeHand || !IsArmed || down)
            {
                EndCharge();
                return true;
            }

            bool overloads = ChargeStrain >= 1f;
            if (_triggerHeld && !overloads) return true;

            float charge = ShotPayload.RoundCharge(Charge);
            _nextFireTime = Time.time + Weapon.firing.interval;
            FireRound(_chargeHand, charge, overloads);   // before it ends: on the host the server checks it at once
            EndCharge();
            return true;
        }

        // ============================================================
        // EVERYONE ELSE
        // ============================================================

        private void TrackCharge()
        {
            if (IsOwner || _charging.Value == _isCharging) return;
            _isCharging = _charging.Value;
            if (_isCharging) _chargeStart = Time.time;
            else
            {
                _chargeEnd = Time.time;
                _chargeHeld = Time.time - _chargeStart;
            }
        }

        /// <summary>SERVER: the charge this shot gets: no more than it was held for, or than the pool can pay for.</summary>
        private float ServerCharge(WeaponDefinition def, float claimed)
        {
            if (!def.firing.Charges) return 1f;
            float held = _isCharging ? Time.time - _chargeStart : Time.time - _chargeEnd <= ChargeRemembered ? _chargeHeld : 0f;
            return Mathf.Clamp01(Mathf.Min(claimed, (held + ChargeSlack) / def.firing.chargeTime, def.firing.ChargeFor(_loadout.Ammo(_loadout.InHand))));
        }
    }
}
