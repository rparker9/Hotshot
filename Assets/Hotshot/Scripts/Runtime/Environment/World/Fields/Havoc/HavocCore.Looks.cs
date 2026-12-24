using Unity.Netcode;
using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// The core's looks, on every machine: the ball (DarkCoreLook) flares with every lash, a crack of dark lightning to whatever
    /// it throws, and it shrinks to nothing as it collapses.
    /// </summary>
    public sealed partial class HavocCore
    {
        private const float CollapseTime = 0.3f;     // s at the end
        private const float LashTime = 0.22f;        // s
        private const float LashWidth = 0.45f;       // of its radius

        private DarkCoreLook _look;

        [Rpc(SendTo.ClientsAndHost)]
        private void LashClientsRpc(ulong bodyId)
        {
            _look.Flare();
            if (!NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(bodyId, out NetworkObject other) ||
                !other.TryGetComponent(out Elements body) || !body.enabled) return;   // gone since
            Vector3 from = _look.Middle, to = body.Surface(from);
            float width = _look.Radius * LashWidth;
            ArcBolt.Play(_look.Arc, from, to, width, LashTime);
            ArcBolt.Play(_look.Arc, from, to, width * 0.5f, LashTime);   // a second, thinner path beside it
        }

        private void Update()
        {
            if (!IsSpawned) return;
            float dt = Time.deltaTime;
            if (Flies) Fly(dt);
            else if (IsServer && !_ending.Value) ServerMove(dt);
            if (_ending.Value) _look.Fade = Mathf.MoveTowards(_look.Fade, 0f, dt / CollapseTime);
        }
    }
}
