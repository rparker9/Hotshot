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
    /// CharacterControl applies it to the character's parts according to what it's doing (on foot, driving,
    /// riding, knocked down). Plain data; default = do nothing.
    /// </summary>
    public struct CharacterIntent
    {
        public Vector2 Move;      // -1..1: walking (x strafe, y forward), or steer (x) and throttle (y) when driving

        public LookMode Look;
        public Vector2 LookDelta; // LookMode.Delta: raw look input (mouse delta)
        public float LookYaw;     // LookMode.At: world heading (degrees)...
        public float LookPitch;   // ...and pitch (degrees, down = positive)

        public bool Jump;         // held. Brake when driving
        public bool Run;          // held. Drift when driving
        public bool Crouch;       // held
        public bool Fire;         // held
        public bool Aim;          // held: aim down sights. Free look when driving

        public bool Interact;     // this tick: use what's in front, or get out of a seat
        public bool Throw;        // this tick
        public int Family;        // this tick: 1-4 = that mod gun family in hand (again: its next form); 0 = none
        public bool Holster;      // this tick: put the gun away
        public bool SwitchWeapon; // this tick: the next family

        // Driving (CharacterMode.Driver)
        public float Throttle;    // -1..1
        public float Steer;       // -1..1
        public bool Brake;        // held (double-tap parks)
        public bool Drift;        // held
        public bool FreeLook;     // held: look around without turning the view with the truck
        public bool Headlights;   // this tick, when driving
    }
}
