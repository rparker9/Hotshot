using UnityEngine;

namespace Hotshot.Core
{
    /// <summary>
    /// On a [SerializeReference] field: the Inspector shows a dropdown of every concrete [Serializable] class that fits
    /// the field's type (e.g. a weapon's shot type: Hitscan, Projectile, Wave), and the chosen one's settings below it.
    /// Drawn by Hotshot.EditorTools.PickTypeDrawer.
    /// </summary>
    public sealed class PickTypeAttribute : PropertyAttribute
    {
    }
}
