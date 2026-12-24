using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Characters
{
    /// <summary>
    /// SERVER: run through by a spear (LonginusSpear), which holds one of the physics bones. They're limp, take no damage from
    /// what they're slammed into, and don't get up. Pinned, the living struggle. A player breaks free sooner by pressing Jump:
    /// the owner sends each press while they're down, and the spear counts them.
    /// </summary>
    public sealed partial class CharacterRagdoll
    {
        private const float HeldFor = 0.25f;       // s: a little longer than between two physics steps
        private const float StruggleGap = 0.12f;   // s
        private const float StruggleKick = 2.5f;   // m/s, one limb at a time
        private const int MostStruggles = 3;       // a physics step: more is a bad client

        private float _nextStruggle;
        private Rigidbody _pinnedTo;   // it moves: the pose is sent from there (MakePose)
        private float _rideUntil;
        private int _struggles;   // presses since the spear last asked

        public Rigidbody ServerSkewer(Collider hit, Vector3 velocity)
        {
            if (!_ready || !RequireServer() || _player.IsSeated) return null;
            if (_phase == Phase.Up) ServerKnockDown(velocity, Center, Vector3.zero);
            else if (IsLimp) PushLimp(velocity - Velocity, Center, ForceMode.VelocityChange);
            if (!IsLimp) return null;   // getting up
            ServerHeld(pinned: false);

            Rigidbody bone = hit.attachedRigidbody;
            if (bone != null && System.Array.IndexOf(_phys, bone) >= 0) return bone;
            for (Transform t = hit.transform; t != null; t = t.parent)   // a hitbox, under its visible bone
            {
                int index = System.Array.IndexOf(_bones, t);
                if (index >= 0) return _phys[index];
            }
            return PhysPelvis;
        }

        public int ServerHeld(bool pinned, Rigidbody on = null)
        {
            if (!_ready || !RequireServer() || !IsLimp) return 0;
            _stun.Stun(HeldFor);
            _pinnedTo = on;
            _rideUntil = Time.time + HeldFor;
            _limpWatchFresh = true;   // being slammed into a wall isn't a crash: the spear's damage was it
            int struggles = Mathf.Min(_struggles, MostStruggles);
            _struggles = 0;
            if (!pinned || IsDead || _frozen || (_player.Life != null && !_player.Life.IsAlive)) return 0;

            if (Time.time >= _nextStruggle)
            {
                _nextStruggle = Time.time + StruggleGap * Random.Range(0.5f, 1.5f);
                _phys[Random.Range(1, _phys.Length)].AddForce(Random.onUnitSphere * StruggleKick, ForceMode.VelocityChange);
            }
            return struggles;
        }

        /// <summary>OWNER, down: Jump was pressed. Only matters if something has hold of them, which the server knows.</summary>
        public void OwnerStruggle()
        {
            if (IsSpawned && _player.IsLocal && _phase == Phase.Down) StruggleServerRpc();   // not an NPC's brain
        }

        [Rpc(SendTo.Server)]
        private void StruggleServerRpc(RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId == OwnerClientId) _struggles++;
        }
    }
}
