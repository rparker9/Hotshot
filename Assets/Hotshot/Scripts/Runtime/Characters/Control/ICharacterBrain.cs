using Hotshot.Player;
namespace Hotshot.Characters
{
    /// <summary>
    /// Decides what a character does: the player's input (PlayerInputRouter) or an AI. One per character, on the
    /// character's root object. CharacterRoot asks it once per frame, on the machine where it's switched on, and
    /// CharacterControl applies the answer.
    ///
    /// The brain only decides. It never moves, shoots or drives anything itself, so the same character parts
    /// serve players and NPCs alike.
    /// </summary>
    public interface ICharacterBrain
    {
        /// <summary>A person plays this character (true for the player's input; false for an AI).</summary>
        bool IsPlayerControlled { get; }

        /// <summary>What the character wants to do this frame.</summary>
        CharacterIntent Think(float deltaTime);
    }
}
