namespace Hotshot.Characters
{
    /// <summary>Which input a prompt refers to (the HUD shows that key's icon).</summary>
    public enum PromptKey
    {
        Interact,   // E
        Throw,      // Q
    }

    /// <summary>
    /// What you're doing, as far as prompts care. The HUD shows the action hints again whenever this changes
    /// (you board, you pick something up), then fades them out.
    /// </summary>
    public enum ModeContext
    {
        None,
        Seated,
        Holding,
        Runaway,   // in a vehicle with nobody at the wheel
    }

    /// <summary>
    /// Something you can do because of what you're doing, not because of what you're looking at:
    /// "Get out" while seated, "Drop" / "Throw" while holding something.
    /// </summary>
    public readonly struct ModeAction
    {
        public readonly PromptKey Key;
        public readonly string Label;

        public ModeAction(PromptKey key, string label)
        {
            Key = key;
            Label = label;
        }
    }
}
