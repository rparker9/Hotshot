using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.Combat
{
    /// <summary>
    /// What a gun that's held on a target shows for as long as shots keep coming (HeldBeam, HeldArc): one per shooter, made the first
    /// time they fire one, with a light. It goes when the shooter does. Each shot feeds it; there's no synced trigger.
    ///
    /// A new one: derive from this with itself as T, build it in Make, end LateUpdate early while Orphaned(), and call Forget from
    /// its own RuntimeInitializeOnLoadMethod (Unity doesn't run those in a generic class).
    /// </summary>
    public abstract class HeldLook<T> : MonoBehaviour where T : HeldLook<T>
    {
        private static readonly Dictionary<Transform, T> s_byShooter = new();

        protected Transform Root { get; private set; }
        protected Light Light { get; private set; }

        /// <summary>This shooter's, made the first time.</summary>
        public static T Of(Transform shooter)
        {
            if (TryOf(shooter, out T look)) return look;
            look = new GameObject($"{shooter.name} {typeof(T).Name}").AddComponent<T>();
            look.Root = shooter;
            look.Light = new GameObject("Light").AddComponent<Light>();
            look.Light.transform.SetParent(look.transform, false);
            look.Light.type = LightType.Point;
            look.Light.shadows = LightShadows.None;
            look.Light.enabled = false;
            look.Make();
            s_byShooter[shooter] = look;
            return look;
        }

        /// <summary>False: they haven't fired one yet.</summary>
        protected static bool TryOf(Transform shooter, out T look) => s_byShooter.TryGetValue(shooter, out look) && look != null;

        /// <summary>With domain reload off, statics survive between plays.</summary>
        protected static void Forget() => s_byShooter.Clear();

        /// <summary>Once, with its Root and Light there (off): the rest of it.</summary>
        protected abstract void Make();

        /// <summary>The shooter is gone, and so is this.</summary>
        protected bool Orphaned()
        {
            if (Root != null) return false;
            Destroy(gameObject);
            return true;
        }

        private void OnDestroy()
        {
            if (Root is not null && s_byShooter.TryGetValue(Root, out T look) && ReferenceEquals(look, this)) s_byShooter.Remove(Root);
        }
    }
}
