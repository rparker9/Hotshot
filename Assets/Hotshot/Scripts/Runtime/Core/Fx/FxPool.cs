using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Hotshot.Core
{
    /// <summary>
    /// Reuses short-lived effects (muzzle flashes, tracers, impacts, projectile visuals) instead of creating and
    /// destroying one every time. Local and cosmetic: nothing here is networked.
    ///
    ///   FxPool.Play(prefab, position, rotation[, parent][, life])   takes an idle copy, or makes one
    ///   FxPool.Release(instance)                                    back to the pool now (a projectile that landed)
    ///   FxPool.ReleaseAfter(instance, seconds)                      back after a while (a tracer)
    ///
    /// An effect goes back to the pool by itself when:
    ///   - its particle systems have all finished (each system's Stop Action is set to None: the pool decides), unless
    ///     it was played to wait for its release (a projectile's visual, whose smoke may stop before it lands);
    ///   - its parent switched off (a gun holstered mid-flash) or it was released;
    ///   - its life ran out. No life given: 10 s, with a warning (a looping effect, or a non-particle one nobody released).
    /// Its parent destroyed mid-effect (a gun model swapped) takes the copy with it; the pool just makes another.
    /// At most MaxPerPrefab copies of one prefab play at once: past that the oldest is cut short and reused.
    /// Console: `fx` lists every pool.
    /// </summary>
    public static class FxPool
    {
        /// <summary>How long an effect may play when no life was given (s) before it's taken back, with a warning.</summary>
        public const float DefaultLife = 10f;
        /// <summary>Most copies of one prefab playing at once.</summary>
        public const int MaxPerPrefab = 64;

        private sealed class Pool
        {
            public GameObject Prefab;
            public string Name;
            public readonly Stack<Entry> Idle = new();
            public int Playing, Created, Reused, CutShort;
            public bool WarnedLong;
        }

        private sealed class Entry
        {
            public GameObject Go;
            public Pool Pool;
            public ParticleSystem[] Roots;     // the systems with no system above them: they play their children
            public TrailRenderer[] Trails;
            public float Until;                // Time.time: taken back by then at the latest
            public bool LifeGiven;             // a life was asked for: running out is expected, no warning
            public bool WaitsForRelease;       // finished particles don't end it: only a release or its life
            public bool Out;
        }

        private static readonly Dictionary<GameObject, Pool> s_pools = new();
        private static readonly Dictionary<GameObject, Entry> s_entries = new();
        private static readonly List<Entry> s_playing = new();
        private static Transform s_root;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_pools.Clear();
            s_entries.Clear();
            s_playing.Clear();
            s_root = null;
        }

        // ============================================================
        // API
        // ============================================================

        /// <summary>
        /// Play an effect here (world position and rotation), under a parent if given. Life (s): taken back by then at
        /// the latest; 0 = when its particles finish, or DefaultLife with a warning. Waits for release: only Release or
        /// its life end it, not its particles finishing. Null if the prefab is null.
        /// </summary>
        public static GameObject Play(GameObject prefab, Vector3 position, Quaternion rotation, Transform parent = null,
                                      float life = 0f, bool waitsForRelease = false)
        {
            if (prefab == null) return null;
            Pool pool = PoolFor(prefab);
            Entry entry = Take(pool);

            Transform t = entry.Go.transform;
            t.SetParent(parent != null ? parent : Root, false);
            t.SetPositionAndRotation(position, rotation);
            t.localScale = prefab.transform.localScale;

            entry.LifeGiven = life > 0f;
            entry.WaitsForRelease = waitsForRelease;
            entry.Until = Time.time + (life > 0f ? life : DefaultLife);
            entry.Out = true;
            pool.Playing++;
            s_playing.Add(entry);

            entry.Go.SetActive(true);
            foreach (TrailRenderer trail in entry.Trails) trail.Clear();   // no streak from where it was last used
            foreach (ParticleSystem system in entry.Roots) system.Play(true);
            return entry.Go;
        }

        /// <summary>Play, and hand back a component on it (a Tracer).</summary>
        public static T Play<T>(T prefab, Vector3 position, Quaternion rotation, Transform parent = null, float life = 0f)
            where T : Component
        {
            if (prefab == null) return null;
            GameObject go = Play(prefab.gameObject, position, rotation, parent, life);
            return go.GetComponent<T>();
        }

        /// <summary>Back to the pool now. Not from the pool: destroyed.</summary>
        public static void Release(GameObject instance)
        {
            if (instance == null) return;
            if (s_entries.TryGetValue(instance, out Entry entry))
            {
                if (entry.Out) Return(entry, s_playing.IndexOf(entry));
            }
            else Object.Destroy(instance);
        }

        /// <summary>Back to the pool after this long (s). Not from the pool: destroyed then.</summary>
        public static void ReleaseAfter(GameObject instance, float seconds)
        {
            if (instance == null) return;
            if (s_entries.TryGetValue(instance, out Entry entry))
            {
                if (!entry.Out) return;
                entry.Until = Time.time + seconds;
                entry.LifeGiven = true;
            }
            else Object.Destroy(instance, seconds);
        }

        // ============================================================
        // INSIDE
        // ============================================================

        private static Transform Root
        {
            get
            {
                if (s_root != null) return s_root;
                var go = new GameObject("[FX Pool]");
                Object.DontDestroyOnLoad(go);
                go.AddComponent<FxPoolRunner>();
                s_root = go.transform;
                return s_root;
            }
        }

        private static Pool PoolFor(GameObject prefab)
        {
            if (s_pools.TryGetValue(prefab, out Pool pool)) return pool;
            pool = new Pool { Prefab = prefab, Name = prefab.name };
            s_pools.Add(prefab, pool);
            return pool;
        }

        private static Entry Take(Pool pool)
        {
            // Too many playing: cut the oldest short.
            if (pool.Playing >= MaxPerPrefab)
            {
                for (int i = 0; i < s_playing.Count; i++)
                {
                    if (s_playing[i].Pool != pool) continue;
                    pool.CutShort++;
                    Return(s_playing[i], i);
                    break;
                }
            }

            while (pool.Idle.Count > 0)
            {
                Entry idle = pool.Idle.Pop();
                if (idle.Go == null) { Lose(idle); continue; }   // destroyed while waiting (shouldn't happen)
                pool.Reused++;
                return idle;
            }
            return Create(pool);
        }

        private static Entry Create(Pool pool)
        {
            GameObject go = Object.Instantiate(pool.Prefab, Root, false);
            go.name = pool.Name;
            go.SetActive(false);

            var roots = new List<ParticleSystem>();
            bool loops = false;
            foreach (ParticleSystem system in go.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = system.main;
                main.stopAction = ParticleSystemStopAction.None;   // the pool takes it back, never Destroy or Disable
                loops |= main.loop;
                Transform above = system.transform.parent;
                if (above == null || above.GetComponentInParent<ParticleSystem>(true) == null) roots.Add(system);
            }
            if (loops)
                Debug.LogWarning($"[FxPool] {pool.Name}: a particle system in it loops, so it never finishes by itself; " +
                                 "each copy is taken back when its life runs out. Untick Looping on every system in it.", pool.Prefab);

            var entry = new Entry
            {
                Go = go,
                Pool = pool,
                Roots = roots.ToArray(),
                Trails = go.GetComponentsInChildren<TrailRenderer>(true),
            };
            s_entries.Add(go, entry);
            pool.Created++;
            return entry;
        }

        /// <summary>Back to idle: stopped, cleared, off, under the pool.</summary>
        private static void Return(Entry entry, int playingIndex)
        {
            if (playingIndex >= 0) s_playing.RemoveAt(playingIndex);
            entry.Out = false;
            entry.Pool.Playing--;
            if (entry.Go == null) { Lose(entry); return; }

            foreach (ParticleSystem system in entry.Roots)
                system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            entry.Go.SetActive(false);
            entry.Go.transform.SetParent(Root, false);
            entry.Pool.Idle.Push(entry);
        }

        /// <summary>Destroyed with its parent: forget it.</summary>
        private static void Lose(Entry entry)
        {
            entry.Pool.Created--;
            s_entries.Remove(entry.Go);   // a destroyed key still matches itself
        }

        /// <summary>Every frame (FxPoolRunner): take back what has finished, been switched off, or run out of life.</summary>
        internal static void Tick()
        {
            float now = Time.time;
            for (int i = s_playing.Count - 1; i >= 0; i--)
            {
                Entry entry = s_playing[i];
                if (entry.Go == null)
                {
                    s_playing.RemoveAt(i);
                    entry.Pool.Playing--;
                    Lose(entry);
                    continue;
                }

                bool done = !entry.Go.activeInHierarchy || (!entry.WaitsForRelease && entry.Roots.Length > 0 && !AnyAlive(entry.Roots));
                if (!done && now >= entry.Until)
                {
                    done = true;
                    if (!entry.LifeGiven && !entry.Pool.WarnedLong)
                    {
                        entry.Pool.WarnedLong = true;
                        Debug.LogWarning($"[FxPool] {entry.Pool.Name}: still playing after {DefaultLife} s, so it was taken " +
                                         (entry.Roots.Length > 0 && !entry.WaitsForRelease
                                             ? "back. Does a particle system in it loop, or last that long?"
                                             : "back. It has no particle system, so it can't finish by itself: whoever plays it " +
                                               "should give it a life or call FxPool.Release."), entry.Pool.Prefab);
                    }
                }
                if (done) Return(entry, i);
            }
        }

        private static bool AnyAlive(ParticleSystem[] roots)
        {
            foreach (ParticleSystem system in roots)
                if (system.IsAlive(true)) return true;
            return false;
        }

        // ============================================================
        // CONSOLE
        // ============================================================

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            ConsoleCommands.Add(new ConsoleCommand
            {
                Name = "fx", Summary = "Lists the effect pools",
                Details = "On this machine: each pooled effect, how many are playing and waiting, how many copies were " +
                          "made and reused, and how many were cut short because too many played at once.",
                Examples = new[] { "fx" },
                Run = call =>
                {
                    call.End();
                    if (s_pools.Count == 0)
                    {
                        call.Say("no effects pooled yet");
                        return;
                    }
                    var text = new StringBuilder();
                    foreach (Pool pool in s_pools.Values)
                    {
                        text.Clear();
                        text.Append(pool.Name).Append(": ").Append(pool.Playing).Append(" playing, ")
                            .Append(pool.Idle.Count).Append(" waiting, ").Append(pool.Created).Append(" made, ")
                            .Append(pool.Reused).Append(" reused");
                        if (pool.CutShort > 0) text.Append(", ").Append(pool.CutShort).Append(" cut short");
                        call.Say(text.ToString());
                    }
                },
            });
        }
    }

    /// <summary>Drives FxPool every frame. On the pool's own object; made by FxPool.</summary>
    [AddComponentMenu("")]
    internal sealed class FxPoolRunner : MonoBehaviour
    {
        private void Update() => FxPool.Tick();
    }
}
