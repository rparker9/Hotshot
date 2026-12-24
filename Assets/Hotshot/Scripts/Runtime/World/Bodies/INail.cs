namespace Hotshot.World
{
    /// <summary>SERVER: one part of a body nailed to something solid (IWorldBody.ServerNail). Whoever nailed it lets it go.</summary>
    public interface INail
    {
        /// <summary>Still in it: not torn out, cut off or gone.</summary>
        bool Holds { get; }

        /// <summary>Pulled out: it's free. Nothing if it was already.</summary>
        void Release();
    }
}
