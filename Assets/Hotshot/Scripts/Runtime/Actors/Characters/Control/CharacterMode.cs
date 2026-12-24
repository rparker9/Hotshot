namespace Hotshot.Characters
{
    /// <summary>
    /// What the character is doing, which decides what its brain's intent does. Comes from the seat they're in
    /// (CharacterRiding.Mode), so it's known on every machine.
    /// Pause is not a mode: it sits on top of any mode and just stops input (see GamePause).
    /// </summary>
    public enum CharacterMode
    {
        OnFoot,     // walk, use and carry things, shoot
        Driver,     // drive, get out. No shooting: hands on the controls.
        Passenger,  // look around, get out. No shooting (for now).
    }

    /// <summary>Rules that more than one system needs, so they're written once.</summary>
    public static class CharacterModeRules
    {
        /// <summary>
        /// Can this mode use a gun at all? Only on foot, for now (seated, the gun is put away). Situational blocks
        /// (carrying, sprinting, reloading) are checked on top of this. The server checks it too.
        /// </summary>
        public static bool CanShoot(this CharacterMode mode) => mode == CharacterMode.OnFoot;
    }
}
