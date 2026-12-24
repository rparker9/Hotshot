using UnityEngine;
using Hotshot.Core;

namespace Hotshot.App
{
    /// <summary>
    /// Persistent root of the application (survives scene loads). Holds the app-wide Core services that
    /// live on its GameObject, so other code asks AppRoot.Instance.Flow instead of knowing where they sit.
    /// Only Core types belong here; UI and gameplay systems must not be reached through AppRoot.
    /// </summary>
    public sealed class AppRoot : MonoBehaviour
    {
        public static AppRoot Instance { get; private set; }

        public AppFlow Flow { get; private set; }
        public NetSession Net { get; private set; }

        private void Awake()
        {
            // Singleton pattern: ensure only one instance of AppRoot exists. If another instance is found, deactivate and destroy this one.
            if (Instance != null && Instance != this)
            {
                gameObject.SetActive(false);
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);

            Flow = GetComponent<AppFlow>();
            Net = GetComponent<NetSession>();
            if (Flow == null) Debug.LogError("AppRoot: no AppFlow on this GameObject.", this);
            if (Net == null) Debug.LogError("AppRoot: no NetSession on this GameObject.", this);
        }
    }
}
