using UnityEngine;
using Hotshot.Characters;

namespace Hotshot.Player
{
    /// <summary>
    /// Reads one of the player's action maps into a CharacterIntent; PlayerInputRouter calls the one for the
    /// map that's on.
    ///   Character map  on foot, or riding as a passenger: body and hands.
    ///   Driving map    in the driver's seat: Drive, plus looking around and getting out.
    /// </summary>
    public static class PlayerInputReader
    {
        public static CharacterIntent ReadCharacter(PlayerControls.CharacterActions a) => new()
        {
            // Body
            Move = a.Move.ReadValue<Vector2>(),
            Look = LookMode.Delta,
            LookDelta = a.Look.ReadValue<Vector2>(),
            Jump = a.Jump.IsPressed(),
            Run = a.Sprint.IsPressed(),
            Crouch = a.Crouch.IsPressed(),

            // Hands
            Interact = a.Interact.triggered,
            InteractHeld = a.Interact.IsPressed(),
            Throw = a.Throw.triggered,
            Fire = a.Fire.IsPressed(),
            Aim = a.Aim.IsPressed(),
            Family = a.Gun1.triggered ? 1 : a.Gun2.triggered ? 2 : a.Gun3.triggered ? 3 : a.Gun4.triggered ? 4 : 0,
            Holster = a.Holster.triggered,
            SwitchWeapon = Mathf.Abs(a.SwitchWeapon.ReadValue<float>()) > 0.01f,
        };

        public static CharacterIntent ReadDriving(PlayerControls.DrivingActions a)
        {
            Vector2 drive = a.Drive.ReadValue<Vector2>();
            return new CharacterIntent
            {
                Look = LookMode.Delta,
                LookDelta = a.Look.ReadValue<Vector2>(),
                Interact = a.Exit.triggered,   // get out
                Drive = new DriveIntent
                {
                    Throttle = drive.y,
                    Steer = drive.x,
                    Brake = a.Brake.IsPressed(),
                    Drift = a.Drift.IsPressed(),
                    FreeLook = a.FreeLook.IsPressed(),
                    Headlights = a.Headlights.triggered,
                    Jump = a.Jump.IsPressed(),
                    Boost = a.Boost.IsPressed(),
                },
            };
        }
    }
}