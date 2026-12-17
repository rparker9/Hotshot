using UnityEngine;
using Hotshot.Characters;

namespace Hotshot.Player
{
    /// <summary>
    /// One frame of the local player's input, read once by PlayerInputRouter (the player's brain), which turns it into a CharacterIntent.
    /// Plain data: default(PlayerInputFrame) means "no input" (used while paused).
    /// </summary>
    public struct PlayerInputFrame
    {
        // WASD: walking, or throttle (y) and steer (x) when driving
        public Vector2 Move;      // WASD: walkin
        public Vector2 Look;      // mouse delta
        public bool Jump;         // held. jump when walking.
        public bool Run;          // held (Shift).
        public bool Crouch;       // held
        public bool Interact;     // pressed this frame (E)
        public bool Throw;        // pressed this frame (Q)
        public bool Fire;         // held
        public bool Aim;          // held (right mouse).
        public int Family;        // pressed this frame (1-4): that family in hand, or its next form; 0 = none
        public bool Holster;      // pressed this frame (X). Put the gun away
        public bool SwitchWeapon; // scrolled this frame. The next family

        // Driving (CharacterMode.Driver)
        public float Throttle;      // -1..1. held (W/S) or (gamepad) triggers. Forward/backward
        public float Steer;         // -1..1. held (A/D) or (gamepad) stick. Left/right
        public bool Brake;          // held (Space) or (gamepad) button. Double-tap parks
        public bool Drift;          // held (Shift) or (gamepad) button. Drift when driving
        public bool FreeLook;       // held (right mouse) or (gamepad) button. Look around without turning the view with the truck
        public bool Headlights;     // pressed this frame (H). Headlights on/off when driving.

        public static PlayerInputFrame Read(PlayerControls.CharacterActions g) => new()
        {
            Move = g.Move.ReadValue<Vector2>(),
            Look = g.Look.ReadValue<Vector2>(),
            Jump = g.Jump.IsPressed(),
            Run = g.Sprint.IsPressed(),
            Crouch = g.Crouch.IsPressed(),
            Interact = g.Interact.triggered,
            Throw = g.Throw.triggered,
            Fire = g.Fire.IsPressed(),
            Aim = g.Aim.IsPressed(),
            Family = g.Gun1.triggered ? 1 : g.Gun2.triggered ? 2 : g.Gun3.triggered ? 3 : g.Gun4.triggered ? 4 : 0,
            Holster = g.Holster.triggered,
            SwitchWeapon = Mathf.Abs(g.SwitchWeapon.ReadValue<float>()) > 0.01f,
        };

        public static PlayerInputFrame ReadDriving(PlayerControls.DrivingActions v)
        {
            Vector2 drive = v.Drive.ReadValue<Vector2>();
            return new PlayerInputFrame
            {
                Throttle = drive.y,
                Steer = drive.x,
                Look = v.Look.ReadValue<Vector2>(),
                Brake = v.Brake.IsPressed(),
                Drift = v.Drift.IsPressed(),
                FreeLook = v.FreeLook.IsPressed(),
                Headlights = v.Headlights.triggered,
                Interact = v.Exit.triggered,
            };
        }
    }
}
