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
        public Vector2 Move;      // WASD: walking, or throttle (y) and steer (x) when driving
        public Vector2 Look;      // mouse delta
        public bool Jump;         // held. Brake when driving
        public bool Run;          // held (Shift). Drift when driving
        public bool Crouch;       // held
        public bool Interact;     // pressed this frame (E)
        public bool Throw;        // pressed this frame (Q)
        public bool Fire;         // held
        public bool Aim;          // held (right mouse). Free look when driving
        public bool Reload;       // pressed this frame
        public bool Headlights;   // pressed this frame (H). Headlights on/off when driving
        public int Family;        // pressed this frame (1-4): that family in hand, or its next form; 0 = none
        public bool Holster;      // pressed this frame (X). Put the gun away
        public bool SwitchWeapon; // scrolled this frame. The next family

        public static PlayerInputFrame Read(PlayerControls.GameplayActions g) => new()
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
            Reload = g.Reload.triggered,
            Headlights = g.Headlights.triggered,
            Family = g.Gun1.triggered ? 1 : g.Gun2.triggered ? 2 : g.Gun3.triggered ? 3 : g.Gun4.triggered ? 4 : 0,
            Holster = g.Holster.triggered,
            SwitchWeapon = Mathf.Abs(g.SwitchWeapon.ReadValue<float>()) > 0.01f,
        };
    }
}
