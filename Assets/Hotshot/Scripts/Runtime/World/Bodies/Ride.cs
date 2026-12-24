using Unity.Netcode;
using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// What a pose that's sent was measured from: the world, or a networked body it rides on (someone pinned to the vehicle). Each
    /// machine puts it back on its own copy of that body, so the two can't come apart however late either is shown.
    /// </summary>
    public struct Ride : INetworkSerializable
    {
        private bool _onBody;
        private NetworkObjectReference _body;

        public bool OnBody => _onBody;

        /// <summary>SERVER: on this body, or in the world if it's null (or isn't spawned).</summary>
        public static Ride On(Rigidbody body)
        {
            if (body == null || !body.TryGetComponent(out NetworkObject on) || !on.IsSpawned) return default;
            return new Ride { _onBody = true, _body = on };
        }

        /// <summary>SERVER: a pose in the world, as it's sent.</summary>
        public void ToSent(ref Vector3 at, ref Quaternion turn)
        {
            if (!_onBody || !_body.TryGet(out NetworkObject on)) return;
            at = on.transform.InverseTransformPoint(at);
            turn = Quaternion.Inverse(on.transform.rotation) * turn;
        }

        /// <summary>The others: back to the world. False: what it rides on isn't here.</summary>
        public bool ToWorld(ref Vector3 at, ref Quaternion turn)
        {
            if (!_onBody) return true;
            if (!_body.TryGet(out NetworkObject on)) return false;
            at = on.transform.TransformPoint(at);
            turn = on.transform.rotation * turn;
            return true;
        }

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref _onBody);
            if (_onBody) s.SerializeValue(ref _body);
        }
    }
}
