namespace Hotshot.Combat
{
    /// <summary>
    /// Someone who carries guns and ammo (the Player's CharacterLoadout). Lets the gun locker move guns and rounds
    /// to and from a player without the Combat code knowing about players. SERVER methods only change things on
    /// the server; the carrier syncs them.
    /// </summary>
    public interface IGunCarrier
    {
        WeaponCatalog Catalog { get; }

        /// <summary>SERVER: the gun in a slot, with the rounds actually in its magazine right now.</summary>
        GunItem ServerGetGun(WeaponDefinition.Slot slot);

        /// <summary>SERVER: put this exact gun in a slot (GunItem.None empties it).</summary>
        void ServerSetGun(WeaponDefinition.Slot slot, GunItem gun);

        /// <summary>Rounds of this calibre carried for reloading.</summary>
        int Reserve(Calibre calibre);

        /// <summary>SERVER: add rounds, up to the calibre's Max Carried. Returns how many fit.</summary>
        int ServerAddAmmo(Calibre calibre, int rounds);
    }
}
