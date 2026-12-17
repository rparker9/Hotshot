using UnityEngine;
using UnityEngine.InputSystem;
using Hotshot.Core;
using Hotshot.Characters;

namespace Hotshot.Player
{
    /// <summary>
    /// YOUR PLAYER ONLY (ILocalPlayerOnly: CharacterRoot switches it on): the player's brain (ICharacterBrain). It owns
    /// your controls, pausing and the cursor, and each frame turns the keys and mouse into a CharacterIntent.
    /// It decides nothing about what the keys do: CharacterControl applies the intent by mode (on foot, driver,
    /// passenger, knocked down), the same way for players and NPCs.
    ///
    /// Paused, or a menu open: an empty intent (nothing pressed, no look), so the trigger lets go, the motor
    /// keeps applying gravity and a vehicle gets "no throttle".
    /// </summary>
    [RequireComponent(typeof(CharacterMovement))]
    public sealed class PlayerInputRouter : MonoBehaviour, ILocalPlayerOnly, ICharacterBrain
    {
        private PlayerControls _controls;
        private CharacterRiding _riding;

        /// <summary>The live actions, so the HUD can show what they're bound to. Null until switched on.</summary>
        public InputAction InteractAction => _controls?.Gameplay.Interact;
        public InputAction ThrowAction => _controls?.Gameplay.Throw;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake() => _riding = GetComponent<CharacterRiding>();

        private void OnEnable()
        {
            _controls = new PlayerControls();
            _controls.Gameplay.Enable();
            _controls.UI.Enable();
            _controls.UI.Pause.performed += OnPausePressed;
            GamePause.Changed += OnPauseChanged;
            MenuFocus.Changed += OnPauseChanged;

            UpdateCursor();
        }

        private void OnDisable() => CleanupInput();

        private void CleanupInput()
        {
            if (_controls == null) return;

            _controls.UI.Pause.performed -= OnPausePressed;
            GamePause.Changed -= OnPauseChanged;
            MenuFocus.Changed -= OnPauseChanged;
            MenuFocus.Set(false);   // a menu can't outlive the player using it
            _controls.Dispose(); // also disables all action maps
            _controls = null;

            SetCursorLocked(false); // back to menus: free the cursor
        }

        // ============================================================
        // THE BRAIN
        // ============================================================

        public bool IsPlayerControlled => true;

        /// <summary>This frame's keys and mouse, as an intent. Empty while paused or while a menu is open.</summary>
        public CharacterIntent Think(float deltaTime)
        {
            if (_controls == null || GamePause.IsPaused || MenuFocus.IsOpen) return default;

            // Driving or not? (CharacterMode.Driver) The input map is different for driving vs walking.
            bool driving = _riding != null && _riding.Mode == CharacterMode.Driver;
            UseMap(driving);

            PlayerInputFrame input = driving ? PlayerInputFrame.ReadDriving(_controls.Vehicle)
                                 : PlayerInputFrame.Read(_controls.Gameplay);

            return new CharacterIntent
            {
                // Walking
                Move = input.Move,
                Look = LookMode.Delta,
                LookDelta = input.Look,
                Jump = input.Jump,
                Run = input.Run,
                Crouch = input.Crouch,
                Fire = input.Fire,
                Aim = input.Aim,
                Interact = input.Interact,
                Throw = input.Throw,
                Family = input.Family,
                Holster = input.Holster,
                SwitchWeapon = input.SwitchWeapon,

                // Driving
                Throttle = input.Throttle,
                Steer = input.Steer,
                Brake = input.Brake,
                Drift = input.Drift,
                FreeLook = input.FreeLook,
                Headlights = input.Headlights,
            };
        }

        // ============================================================
        // PAUSE
        // ============================================================

        /// <summary>Esc: closes an open menu (e.g. the debug console) first, otherwise pauses or unpauses.</summary>
        private void OnPausePressed(InputAction.CallbackContext _)
        {
            if (MenuFocus.IsOpen) MenuFocus.Set(false);
            else GamePause.Toggle();
        }

        // The cursor has one owner: locked while playing, free while paused or out of the game.
        private void OnPauseChanged(bool _) => UpdateCursor();

        /// <summary>Locked while playing; free while paused or while a menu is open.</summary>
        private static void UpdateCursor() => SetCursorLocked(!GamePause.IsPaused && !MenuFocus.IsOpen);

        private static void SetCursorLocked(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        /// <summary>Driver: the Vehicle map; anything else (on foot, passenger): Gameplay. UI stays on (Pause).</summary>
        private void UseMap(bool driving)
        {
            if (_controls.Vehicle.enabled == driving) return;
            if (driving) { _controls.Gameplay.Disable(); _controls.Vehicle.Enable(); }
            else { _controls.Vehicle.Disable(); _controls.Gameplay.Enable(); }
        }
    }
}
