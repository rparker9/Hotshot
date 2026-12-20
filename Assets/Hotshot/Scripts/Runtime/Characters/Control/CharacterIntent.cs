using UnityEngine;

namespace Hotshot.Characters
{
    /// <summary>How a brain wants to turn the aim this tick.</summary>
    public enum LookMode
    {
        /// <summary>Leave the aim alone (paused, a menu open, or nothing to look at).</summary>
        None,
        /// <summary>Turn by LookDelta, like a mouse (the player).</summary>
        Delta,
        /// <summary>Aim at LookYaw / LookPitch outright (an AI aims at things).</summary>
        At,
    }

    /// <summary>
    /// What a character wants to do this tick, from its brain (ICharacterBrain): the player's input, or an AI.
    /// CharacterControl applies it according to what the character is doing (on foot, driving, riding, knocked
    /// down). Plain data; default = do nothing.
    ///
    /// Three groups: the body (moving, looking), the hands (using things, the gun), and Drive (the driver's seat
    /// only). A brain fills what makes sense for its mode; the rest stays default.
    /// </summary>
    public struct CharacterIntent
    {
        // ---- Body ----
        public Vector2 Move;      // -1..1: x strafe, y forward
        public LookMode Look;
        public Vector2 LookDelta; // LookMode.Delta: raw look input (mouse delta)
        public float LookYaw;     // LookMode.At: world heading (degrees)...
        public float LookPitch;   // ...and pitch (degrees, down = positive)
        public bool Jump;         // held
        public bool Run;          // held
        public bool Crouch;       // held

        // ---- Hands ----
        public bool Interact;     // this tick: use what's in front; seated: get out
        public bool InteractHeld; // held down: keep using something that takes a while (a revive)
        public bool Throw;        // this tick
        public bool Fire;         // held
        public bool Aim;          // held: aim down sights
        public int Family;        // this tick: 1-4 = that mod gun family in hand (again: its next form); 0 = none
        public bool Holster;      // this tick: put the gun away
        public bool SwitchWeapon; // this tick: the next family

        // ---- Driving ----
        public DriveIntent Drive; // read only in the driver's seat (CharacterMode.Driver)
    }

    /// <summary>The driver's hands and feet. Ignored in any other mode.</summary>
    public struct DriveIntent
    {
        public float Throttle;    // -1..1: forward / reverse
        public float Steer;       // -1..1: left / right
        public bool Brake;        // held (double-tap parks)
        public bool Drift;        // held
        public bool FreeLook;     // held: look around without the view turning with the truck
        public bool Headlights;   // this tick: on / off
        public bool Jump;         // held: charge the jump; let go: jump
        public bool Boost;        // held; each press fires a burst from the nitro tank
    }
}
