using System.Runtime.CompilerServices;
using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Core
{
    /// <summary>
    /// Base for Hotshot's networked components. Adds authority guards that fail LOUDLY.
    ///
    /// Naming conventions:
    ///   ServerFoo()      server-only method. Start it with RequireServer().
    ///   OwnerFoo()       owner-only method. Start it with RequireOwner().
    ///   FooServerRpc     RPC sent to the server       [Rpc(SendTo.Server)]
    ///   FooOwnerRpc      RPC sent to the owner        [Rpc(SendTo.Owner)]
    ///   FooClientsRpc    RPC broadcast to clients     [Rpc(SendTo.Everyone / NotOwner / ...)]
    ///   FooTargetRpc     RPC to chosen clients        [Rpc(SendTo.SpecifiedInParams)]
    ///
    /// RequireServer is for CALLER MISTAKES (client code calling server API). For code that legitimately runs
    /// on every machine and only does work on the server (FixedUpdate, OnNetworkSpawn setup), keep a plain
    /// "if (!IsServer) return;". That isn't an error.
    /// </summary>
    public abstract class NetBehaviour : NetworkBehaviour
    {
        /// <summary>
        /// True on the server. Anywhere else, logs an error naming the method and returns false:
        /// <code>if (!RequireServer()) return;</code>
        /// </summary>
        protected bool RequireServer([CallerMemberName] string caller = "")
        {
            if (IsServer) return true;

            string where = IsSpawned ? "a client" : "an object that isn't spawned";
            Debug.LogError($"[{GetType().Name}] {name}: {caller} is server-only but was called on {where}.", this);
            return false;
        }

        /// <summary>
        /// True on the owner. Anywhere else, logs an error naming the method and returns false:
        /// <code>if (!RequireOwner()) return;</code>
        /// </summary>
        protected bool RequireOwner([CallerMemberName] string caller = "")
        {
            if (IsOwner) return true;

            string where = IsSpawned ? "a machine that doesn't own it" : "an object that isn't spawned";
            Debug.LogError($"[{GetType().Name}] {name}: {caller} is owner-only but was called on {where}.", this);
            return false;
        }
    }
}
