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
    /// Input maps (PlayerControls): Character on foot or as a passenger, Driving in the driver's seat, UI always
    /// (Pause). Only one of Character and Driving is on at a time, so they can share keys. PlayerInputReader
    /// turns the map that's on into the intent.
    /// </summary>
    [RequireComponent(typeof(CharacterMovement))]
    public sealed class PlayerInputRouter : MonoBehaviour, ILocalPlayerOnly, ICharacterBrain
    {
        private PlayerControls _controls;
        private CharacterRiding _riding;

        /// <summary>The live actions, so the HUD can show what they're bound to. Null until switched on.</summary>
        public InputAction InteractAction => _controls?.Character.Interact;
        public InputAction ThrowAction => _controls?.Character.Throw;
        public InputAction ExitAction => _controls?.Driving.Exit;

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake()
        {
            _riding = GetComponent<CharacterRiding>();
            if (_riding == null)
                Debug.LogError($"[PlayerInputRouter] {name}: no CharacterRiding, so the Driving map never turns on.", this);
        }

        private void OnEnable()
        {
            _controls = new PlayerControls();
            _controls.Character.Enable();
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

            bool driving = _riding != null && _riding.Mode == CharacterMode.Driver;
            UseMap(driving);
            return driving ? PlayerInputReader.ReadDriving(_controls.Driving)
                           : PlayerInputReader.ReadCharacter(_controls.Character);
        }

        // ============================================================
        // INPUT MAPS
        // ============================================================

        /// <summary>Driver: the Driving map; anything else (on foot, passenger): Character. UI stays on (Pause).</summary>
        private void UseMap(bool driving)
        {
            if (_controls.Driving.enabled == driving) return;
            if (driving) { _controls.Character.Disable(); _controls.Driving.Enable(); }
            else { _controls.Driving.Disable(); _controls.Character.Enable(); }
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
    }
}
