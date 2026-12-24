using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// On physics that isn't under the body it belongs to (a ragdoll's physics skeleton): points back to that body, so
    /// WorldBodies.Of finds it. Added from code.
    /// </summary>
    public sealed class BodyLink : MonoBehaviour
    {
        public IWorldBody Body { get; set; }
    }
}
