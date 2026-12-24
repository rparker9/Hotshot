using UnityEngine;

namespace Hotshot.Characters
{
    /// <summary>
    /// Applies a brain's intent to the character's parts, according to what the character is doing:
    ///   on foot    walk, use and carry things, choose and fire weapons (not while carrying or sprinting);
    ///   driver     Drive (throttle, steer, brake, drift, free look, headlights); Interact gets out; no shooting;
    ///   passenger  look around, get out; no shooting (for now: CharacterMode.CanShoot);
    ///   knocked down (ragdoll): look only; the trigger lets go. Jump struggles against a spear.
    /// The same rules for a player and an NPC: only the brain differs. Every mode still runs with an empty
    /// intent, so the motor keeps applying gravity and deceleration, the trigger lets go, and a vehicle gets
    /// "no throttle".
    ///
    /// A plain class owned by CharacterRoot, which ticks it once per frame (Update) wherever the brain is on.
    /// </summary>
    public sealed class CharacterControl
    {
        private readonly CharacterRoot _character;

        /// <summary>
        /// One scroll swaps once: a trackpad sends many small scrolls in a row.
        /// </summary>
        private const float ScrollSwitchCooldown = 0.25f;
        private float _nextScrollSwitch;
        private bool _jumpHeld;

        public CharacterControl(CharacterRoot character) => _character = character;

        private CharacterMovement Motor => _character.Movement;
        private CharacterAim Aim => _character.Aim;
        private CharacterInteraction Interactor => _character.Interaction;
        private CharacterRiding Seat => _character.Riding;
        private CharacterShooting Weapon => _character.Shooting;
        private CharacterLoadout Loadout => _character.Loadout;
        private CharacterRagdoll Ragdoll => _character.Ragdoll;

        /// <summary>
        /// Apply this frame's intent.
        /// </summary>
        public void Tick(in CharacterIntent intent, float dt)
        {
            if (Motor == null) return;   // CharacterRoot reports a missing CharacterMovement at spawn

            // The aim first, so everything after (the interaction raycast, the shot) uses this frame's view.
            ApplyLook(intent, dt);

            // A held use (a revive) lasts while Interact is held, on foot and standing.
            bool down = Ragdoll != null && Ragdoll.IsDown;
            if (Interactor != null)
                Interactor.SetUseHeld(intent.InteractHeld && !down && (Seat == null || Seat.Mode == CharacterMode.OnFoot));

            // Knocked down (ragdoll): look around, nothing else. The trigger lets go.
            bool jumped = intent.Jump && !_jumpHeld;
            _jumpHeld = intent.Jump;
            if (down)
            {
                if (jumped) Ragdoll.OwnerStruggle();   // pinned by a spear: each press gets them free sooner
                UpdateWeapon(default, allowed: false);
                return;
            }

            switch (Seat != null ? Seat.Mode : CharacterMode.OnFoot)
            {
                case CharacterMode.OnFoot: UpdateOnFoot(intent, dt); break;
                case CharacterMode.Driver: UpdateDriver(intent, dt); break;
                case CharacterMode.Passenger: UpdatePassenger(intent, dt); break;
            }
        }

        private void ApplyLook(in CharacterIntent intent, float dt)
        {
            if (Aim == null) return;
            switch (intent.Look)
            {
                case LookMode.Delta: Aim.ApplyLook(intent.LookDelta, dt); break;
                case LookMode.At: Aim.SetAngles(intent.LookYaw, intent.LookPitch); break;
            }
        }

        // ============================================================
        // MODES
        // ============================================================

        /// <summary>Walk, use and carry things, shoot (not while carrying or sprinting).</summary>
        private void UpdateOnFoot(in CharacterIntent intent, float dt)
        {
            if (Interactor != null)
            {
                if (intent.Interact) Interactor.RequestPrimaryAction();
                if (intent.Throw) Interactor.RequestThrow();
            }

            bool carrying = Interactor != null && Interactor.CanThrow;
            UpdateWeaponChoice(intent);
            UpdateWeapon(intent, allowed: !carrying && !Motor.IsSprinting);

            // Run: held while moving forward, becomes sprint
            Motor.Move(intent.Move, Yaw, Pitch, intent.Jump, intent.Run, intent.Crouch, dt);
        }

        /// <summary>intent.Drive drives the truck; Interact gets out. No shooting.</summary>
        private void UpdateDriver(in CharacterIntent intent, float dt)
        {
            if (intent.Interact) Seat.RequestExit();
            if (intent.Drive.Headlights) Seat.RequestToggleHeadlights();
            Seat.SetDriverInput(intent.Drive);
            UpdateWeapon(intent, allowed: false);
            StandStill(dt);
        }

        /// <summary>Look around from the seat. No shooting for now (the gun is put away). Interact gets out.</summary>
        private void UpdatePassenger(in CharacterIntent intent, float dt)
        {
            if (intent.Interact) Seat.RequestExit();
            UpdateWeapon(intent, allowed: false);   // no shooting as a passenger (for now): CharacterMode.CanShoot
            StandStill(dt);
        }

        // ============================================================
        // HELPERS
        // ============================================================

        /// <summary>Called in every mode, so the trigger and aim always let go when shooting stops being allowed.</summary>
        private void UpdateWeapon(in CharacterIntent intent, bool allowed)
        {
            if (Weapon == null) return;
            Weapon.SetTrigger(allowed && intent.Fire);
            Weapon.SetAiming(allowed && intent.Aim);
        }

        /// <summary>
        /// A family in hand (the same one again: its next form), holster, or the next family. On foot only.
        /// </summary>
        private void UpdateWeaponChoice(in CharacterIntent intent)
        {
            if (Loadout == null) return;

            if (intent.Holster) Loadout.Holster();
            else if (intent.Family > 0) Loadout.Select(intent.Family - 1);
            else if (intent.SwitchWeapon && Time.unscaledTime >= _nextScrollSwitch)
            {
                _nextScrollSwitch = Time.unscaledTime + ScrollSwitchCooldown;
                Loadout.Cycle();
            }
        }

        /// <summary>Seated: no movement, but the motor still runs so it keeps publishing aim.</summary>
        private void StandStill(float dt) => Motor.Move(Vector2.zero, Yaw, Pitch, false, false, false, dt);

        private float Yaw => Aim != null ? Aim.WorldYaw : _character.transform.eulerAngles.y;
        private float Pitch => Aim != null ? Aim.PitchDegrees : 0f;
    }
}
