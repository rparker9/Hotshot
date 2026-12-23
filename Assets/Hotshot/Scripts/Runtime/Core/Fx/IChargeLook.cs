namespace Hotshot.Core
{
    /// <summary>On an effect prefab that shows how charged a shot is: the ball growing at a gun's muzzle.</summary>
    public interface IChargeLook
    {
        /// <param name="charge">0 (a tap) to 1 (full).</param>
        /// <param name="strain">Held at full: 0 to 1, about to go off in the hands.</param>
        void ShowCharge(float charge, float strain);
    }
}
