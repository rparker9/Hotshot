using System;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace Hotshot.Core
{
    public sealed class NetSession : MonoBehaviour
    {
        public event Action Connected;
        public event Action Disconnected;

        [Header("Spawning")]
        [Tooltip("What the spawn point is snapped down onto")]
        [SerializeField] private LayerMask spawnGroundMask = ~0;

        [Header("Transport")]
        [SerializeField] private string listenAddress = "0.0.0.0";
        [SerializeField] private ushort port = 7777;

        [Header("Limits")]
        [SerializeField] private int maxPlayers = 8;

        private NetworkManager _nm;
        private UnityTransport _utp;

        private void Start() => EnsureReady();

        /// <summary>
        /// Ensures that the network session is properly initialized and ready for hosting or joining a game. 
        /// This method checks for the presence of the NetworkManager and UnityTransport components, sets up connection approval, and subscribes to client connection events. 
        /// This method runs once, either from the Start method (here) or from the first call to StartHost, StartClient, or StartSolo, whichever occurs first.
        /// </summary>
        /// <returns>True if the session is ready, false otherwise.</returns>
        private bool EnsureReady()
        {
            // Validate that the UnityTransport component is present and ready. If it is already initialized, return true.
            if (_utp != null) 
                return true;

            // If we've reached this point, it means the UnityTransport component is not yet initialized.
            // We need to check for the presence of the NetworkManager and UnityTransport components, set up connection approval, and subscribe to client connection events.
            // Check for their presence and log errors if they are missing.
            _nm = NetworkManager.Singleton;
            if (_nm == null)
            {
                Debug.LogError("NetSession: NetworkManager.Singleton is null.");
                return false;
            }

            _utp = _nm.GetComponent<UnityTransport>();
            if (_utp == null)
            {
                Debug.LogError("NetSession: UnityTransport missing on NetworkManager.");
                return false;
            }

            // Configure the NetworkManager for connection approval and subscribe to client connection events.
            _nm.NetworkConfig.ConnectionApproval = true;
            _nm.ConnectionApprovalCallback = ApprovalCheck;

            // Subscribe to client connection and disconnection events
            _nm.OnClientConnectedCallback += OnClientConnected;
            _nm.OnClientDisconnectCallback += OnClientDisconnected;

            return true;
        }

        public void StartHost()
        {
            if (!EnsureReady()) return;
            _utp.SetConnectionData(listenAddress, port);
            _nm.StartHost();
        }

        public void StartClient(string address)
        {
            if (!EnsureReady()) return;
            _utp.SetConnectionData(address, port);
            _nm.StartClient();
        }

        /// <summary>
        /// A host that only listens on this machine (127.0.0.1): plays exactly like hosting, but nobody can join.
        /// Returns false if it couldn't start (for example, another instance already has the port).
        /// </summary>
        public bool StartSolo()
        {
            if (!EnsureReady()) return false;
            _utp.SetConnectionData("127.0.0.1", port, "127.0.0.1");
            if (_nm.StartHost()) return true;

            Debug.LogError($"NetSession: solo start failed. Is another instance using port {port}?");
            return false;
        }

        public void Shutdown()
        {
            if (_nm != null)
                _nm.Shutdown();
        }

        /// <summary>
        /// Determines whether a client connection is approved and configures the player spawn pose.
        /// The approval criteria include:
        ///     - Checking if the NetworkManager is null (not ready), in which case the connection is rejected.
        ///     - Ensuring that the current number of connected clients does not exceed the maximum allowed players.
        /// If approved, it sets the player's spawn position and rotation based on the available spawn point.
        /// </summary>
        /// <param name="req">The connection approval request.z</param>
        /// <param name="res">The response to populate with the approval decision and spawn settings.</param>
        private void ApprovalCheck(NetworkManager.ConnectionApprovalRequest req, NetworkManager.ConnectionApprovalResponse res)
        {
            // Check if the NetworkManager is ready. If it is not, reject the connection request.
            if (_nm == null)
            {
                res.Approved = false;
                res.Reason = "Server not ready";
                res.Pending = false;
                return;
            }

            // Reject connection requests if the current number of connected clients has reached the maximum allowed players.
            int current = _nm.ConnectedClientsIds.Count;
            if (current >= maxPlayers)
            {
                res.Approved = false;
                res.Reason = "Server full";
                res.Pending = false;
                return;
            }

            // Spawn settings
            res.Approved = true;
            res.CreatePlayerObject = true;
            res.Pending = false;

            // Attempt to find a valid spawn position and rotation for the player.
            // No valid PlayerSpawn: still approved, spawns at the origin (PlayerSpawn.Find has logged why).
            if (!TryGetSpawnPose(out Vector3 pos, out Quaternion rot))
                return; // PlayerSpawn.Find has already logged why

            // Set the approved spawn position and rotation for the player.
            res.Position = pos;
            res.Rotation = rot;
        }

        /// <summary>
        /// Invokes the connected event action when the local client connects.
        /// </summary>
        /// <param name="clientId">The identifier of the connected client.</param>
        private void OnClientConnected(ulong clientId)
        {
            if (_nm != null && clientId == _nm.LocalClientId)
                Connected?.Invoke();
        }

        /// <summary>
        /// Gets the spawn position and rotation.
        /// </summary>
        private bool TryGetSpawnPose(out Vector3 pos, out Quaternion rot)
        {
            pos = default;
            rot = default;

            PlayerSpawn spawn = PlayerSpawn.Find();
            if (spawn == null)
                return false;

            pos = spawn.transform.position;
            rot = spawn.transform.rotation;

            // Snap to ground
            if (Physics.Raycast(pos + Vector3.up * 5f, Vector3.down, out var hit, 100f, spawnGroundMask, QueryTriggerInteraction.Ignore))
            {
                // Slightly above ground to avoid initial overlap
                pos = hit.point + Vector3.up * 0.05f;
            }

            return true;
        }

        /// <summary>
        /// Invokes the disconnected event when the local client disconnects.
        /// </summary>
        /// <param name="clientId">The identifier of the disconnected client.</param>
        private void OnClientDisconnected(ulong clientId)
        {
            if (_nm != null && clientId == _nm.LocalClientId)
                Disconnected?.Invoke();
        }
    }
}
