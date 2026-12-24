using System;
using UnityEngine;
using Hotshot.World;

namespace Hotshot.Claimants
{
    /// <summary>
    /// SERVER: what a spear does to it (the Longinus, through IWorldBody).
    ///  - Through the knot, light enough (Heaviest Carried): torn off everything and dragged away, limp until it stops. Pinned, only
    ///    the knot is held: its tentacles go on holding and grabbing.
    ///  - Through the knot of a bigger one with something solid right behind: held there.
    ///  - Through a tentacle: its tip is nailed to what's behind. It can't let go, and it's a leash: the knot gets no further than the
    ///    tentacle is long. Straining against it (its other ropes pulling away) tears the tentacle off in the end, sooner the bigger
    ///    it is. The others only draw it (NetHold.Nailed).
    /// </summary>
    public sealed partial class ClaimantMass
    {
        private const float DraggedFor = 0.06f;      // s: a little longer than between two physics steps
        private const float NailStretch = 1.5f;      // times its length: a tentacle can be nailed this far from the knot; it's hauled in
        private const float HaulIn = 6f;             // 1/s: how quickly
        private const float MostHaul = 8f;           // m/s
        private const float KnotReach = 1f;          // m behind the knot: something solid there, and a big one is held to it
        private const float DraggedTears = 1.1f;     // times its length: dragged off by another spear, a nailed tentacle goes

        private sealed class TentacleNail : INail
        {
            public ClaimantMass On;
            public int Tentacle;
            public float Strain;   // 1 = torn off

            public bool Holds => On != null && On._nails[Tentacle] == this;

            public void Release()
            {
                if (Holds) On.Unnail(Tentacle);
            }
        }

        private sealed class KnotNail : INail
        {
            public ConfigurableJoint Joint;

            public bool Holds => Joint != null;   // it breaks by itself

            public void Release()
            {
                if (Joint != null) Destroy(Joint);
            }
        }

        private TentacleNail[] _nails = new TentacleNail[0];
        private Vector3 _effort;      // m/s²: what its ropes pull it with this step
        private float _draggedUntil;

        /// <summary>SERVER: a spear went through it, and has hold of it.</summary>
        public event Action Speared;
        /// <summary>SERVER: it tore this nailed tentacle off.</summary>
        public event Action<int> Ripped;

        private bool IsDragged => Time.time < _draggedUntil;

        /// <summary>SERVER: nailed: it can't be given other work.</summary>
        public bool IsNailed(int tentacle) => tentacle < _nails.Length && _nails[tentacle] != null;

        /// <summary>SERVER, debug: how many are nailed, and how near the worst of them is to coming off (0 to 1).</summary>
        public int Nails(out float strain)
        {
            int count = 0;
            strain = 0f;
            foreach (TentacleNail nail in _nails)
            {
                if (nail == null) continue;
                count++;
                strain = Mathf.Max(strain, nail.Strain);
            }
            return count;
        }

        private bool TryFindTentacle(Collider hit, out int tentacle)
        {
            tentacle = -1;
            return hit.TryGetComponent(out Hotshot.Combat.Hitbox hitbox) && TryFindTentacle(hitbox, out tentacle);
        }

        public Rigidbody ServerSkewer(Collider hit, Vector3 velocity)
        {
            if (!_built || !RequireServer() || _rb.isKinematic) return null;   // kinematic: dead, and being carried
            if (TryFindTentacle(hit, out _) || Mass > _motor.Profile.clinging.heaviestCarried) return null;
            ServerShakeOff(velocity - _rb.linearVelocity);
            ServerHeld(pinned: false);
            Speared?.Invoke();
            return _rb;
        }

        public int ServerHeld(bool pinned)
        {
            if (!pinned) _draggedUntil = Time.time + DraggedFor;
            return 0;
        }

        public bool CanNail(Collider hit, Vector3 from, Vector3 to)
        {
            if (!_built || _dead || _rb.isKinematic) return false;
            if (!TryFindTentacle(hit, out int i))
                return Mass > _motor.Profile.clinging.heaviestCarried && Vector3.Distance(from, to) <= Radius * 2.6f + KnotReach;
            return _nails[i] == null && JobOf(i) != JobKind.Severed && Vector3.Distance(_rb.position, to) <= _tentacles[i].Length * NailStretch;
        }

        public INail ServerNail(Collider hit, Vector3 from, Vector3 to, Vector3 normal, float strength)
        {
            if (!RequireServer() || !CanNail(hit, from, to)) return null;
            INail nail;
            if (TryFindTentacle(hit, out int i))
            {
                ClaimantTentacle tentacle = _tentacles[i];
                nail = _nails[i] = new TentacleNail { On = this, Tentacle = i };
                _motor.ServerSetJob(i, TentacleJob.Hold);   // drawn holding on, whatever it was doing
                tentacle.Nailed = true;
                tentacle.World = true;
                tentacle.Collider = null;
                tentacle.Local = to;
                tentacle.LocalNormal = normal;
                tentacle.Now = ClaimantTentacle.State.Holding;
            }
            else
            {
                var joint = _rb.gameObject.AddComponent<ConfigurableJoint>();   // to the world, where it is
                joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Locked;
                joint.breakForce = strength * Mass / _motor.Profile.clinging.heaviestCarried;   // for its size: its own ropes don't tear it out
                _rb.linearVelocity = Vector3.zero;   // stopped by the spear, not by the joint: that would break it
                nail = new KnotNail { Joint = joint };
            }
            Speared?.Invoke();
            return nail;
        }

        private void Unnail(int i)
        {
            if (_nails[i] == null) return;
            _nails[i] = null;
            _tentacles[i].Nailed = false;
            _tentacles[i].LetGo(0.3f);
        }

        /// <summary>Every physics step, after its ropes: no further from a nailed tip than that tentacle is long.</summary>
        private void Leash(float dt)
        {
            for (int i = 0; i < _nails.Length; i++)
            {
                TentacleNail nail = _nails[i];
                if (nail == null) continue;
                if (JobOf(i) == JobKind.Severed)   // shot off
                {
                    Unnail(i);
                    continue;
                }
                ClaimantTentacle tentacle = _tentacles[i];
                Vector3 away = _rb.position - tentacle.Hold;
                float distance = away.magnitude, over = distance - tentacle.Length;
                if (over <= 0f) continue;
                away /= distance;

                float most = -Mathf.Min(over * HaulIn, MostHaul);   // how fast it may go away from it: not at all, and back in
                float going = Vector3.Dot(_rb.linearVelocity + (_effort + Physics.gravity) * dt, away);
                if (going > most) _rb.AddForce(away * (most - going), ForceMode.VelocityChange);

                float straining = Mathf.Clamp01(Vector3.Dot(_effort, away) / Mathf.Max(0.1f, mostPull * -Physics.gravity.y));
                nail.Strain += straining * Scale * dt / _motor.Profile.clinging.nailedTearTime;
                if (nail.Strain < 1f && !(IsDragged && distance > tentacle.Length * DraggedTears)) continue;
                Unnail(i);
                Ripped?.Invoke(i);
            }
        }
    }
}
