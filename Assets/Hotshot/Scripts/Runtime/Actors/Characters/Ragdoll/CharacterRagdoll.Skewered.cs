using UnityEngine;
using Hotshot.World;

namespace Hotshot.Characters
{
    /// <summary>
    /// SERVER: run through by a spear (LonginusSpear), which holds one of the physics bones. They're limp, take no damage from
    /// what they're slammed into, and don't get up. Pinned, the living kick about.
    /// </summary>
    public sealed partial class CharacterRagdoll : ISpearable
    {
        private const float HeldFor = 0.25f;       // s: a little longer than between two physics steps
        private const float StruggleGap = 0.12f;   // s
        private const float StruggleKick = 2.5f;   // m/s, one limb at a time

        private float _nextStruggle;
        private Rigidbody _pinnedTo;   // it moves: the pose is sent from there (MakePose)
        private float _rideUntil;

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

        public void ServerHeld(bool pinned, Rigidbody on = null)
        {
            if (!_ready || !RequireServer() || !IsLimp) return;
            _stun.Stun(HeldFor);
            _pinnedTo = on;
            _rideUntil = Time.time + HeldFor;
            _limpWatchFresh = true;   // being slammed into a wall isn't a crash: the spear's damage was it
            if (!pinned || IsDead || _frozen || (_player.Life != null && !_player.Life.IsAlive)) return;

            if (Time.time < _nextStruggle) return;
            _nextStruggle = Time.time + StruggleGap * Random.Range(0.5f, 1.5f);
            _phys[Random.Range(1, _phys.Length)].AddForce(Random.onUnitSphere * StruggleKick, ForceMode.VelocityChange);
        }
    }
}
