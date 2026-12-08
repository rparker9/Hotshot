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
        public bool Sidearm;      // pressed this frame (1). Sidearm in hand, or holster it
        public bool LongGun;      // pressed this frame (2). Long gun in hand, or holster it
        public bool SwitchWeapon; // scrolled this frame. Swap to the other carried gun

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
            Sidearm = g.Sidearm.triggered,
            LongGun = g.LongGun.triggered,
            SwitchWeapon = Mathf.Abs(g.SwitchWeapon.ReadValue<float>()) > 0.01f,
        };
    }
}
