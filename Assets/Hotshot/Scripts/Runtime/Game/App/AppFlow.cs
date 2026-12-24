using UnityEngine;
using UnityEngine.SceneManagement;
using Hotshot.Core;
using Hotshot.UI;

namespace Hotshot.App
{
    /// <summary>
    /// Manages the application flow for hosting and joining games, handling network connections and user interface
    /// transitions.
    /// </summary>
    /// <remarks>AppFlow coordinates the initialization and teardown of network sessions and updates the user
    /// interface in response to connection events. It provides methods to host a new game, join an existing game by
    /// address, and disconnect back to the main menu. This class is intended to be attached to a Unity GameObject and
    /// relies on the presence of NetSession and UIRoot components in the scene.</remarks>
    public sealed class AppFlow : MonoBehaviour
    {
        private NetSession _net;
        private UIRoot _ui;

        private void Start()
        {
            // Initialize references to NetSession and UIRoot components.
            _net = GetComponent<NetSession>();
            _ui = GetComponent<UIRoot>();

            // Subscribe to network connection events.
            _net.Connected += OnConnected;
            _net.Disconnected += OnDisconnected;

            // If Solo Play is enabled, skip the main menu and start hosting a game on this machine only.
            if (SoloPlay.Enabled)
            {
                Debug.LogWarning("[AppFlow] Solo Play is on: skipping the menu and hosting on this machine only. " +
                                 "Turn it off under Tools > Hotshot > Solo Play.");

                // Attempt a solo start; if it fails, show the main menu instead.
                _ui.ShowConnecting(true);
                if (_net.StartSolo()) 
                    return;
                _ui.ShowConnecting(false);
            }

            // Show the main menu at startup.
            _ui.ShowMainMenu(); 
        }

        /// <summary>
        /// Initiates the hosting process for the game and updates the user interface to indicate that a connection is being
        /// established.
        /// </summary>
        public void HostGame()
        {
            _ui.ShowConnecting(true);
            _net.StartHost();
        }

        /// <summary>
        /// Initiates the process of joining a game by connecting to the specified server address.
        /// </summary>
        /// <param name="address">The server address to connect to for joining the game.</param>
        public void JoinGame(string address)
        {
            _ui.ShowConnecting(true);
            _net.StartClient(address);
        }

        public void DisconnectToMenu()
        {
            _ui.ShowConnecting(true);
            _net.Shutdown();
            // OnDisconnected will finish the transition.
        }

        private void OnConnected()
        {
            GamePause.Set(false);
            _ui.ShowInGame();
            _ui.ShowConnecting(false);
        }

        private void OnDisconnected()
        {
            GamePause.Set(false);
            _ui.ShowMainMenu();
            _ui.ShowConnecting(false);
        }
    }
}
