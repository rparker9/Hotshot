using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// SERVER: Rigidbodies frozen solid. Jointed ones (a ragdoll) are welded into one stiff piece in the pose they're in,
    /// and all of them slide. Freeze and Thaw in a physics step: between steps, interpolated bodies aren't quite where the
    /// physics has them, and they'd be welded in a pose they don't have.
    ///
    /// Each body is welded to the first (the pelvis), not to its neighbour, so the give in the welds doesn't add up along
    /// a limb. Meanwhile the joints' own limits are opened: a pose just past one would fight its weld.
    /// </summary>
    public sealed class FrozenBodies
    {
        private const float Friction = 0.03f;
        private const float OpenAngle = 177f;   // °: the widest a joint's limit goes
        private const int SolverSteps = 20;     // Unity's default (6) leaves the welds springy

        private struct Slid
        {
            public Collider Collider;
            public PhysicsMaterial Was;
        }

        private struct Opened
        {
            public CharacterJoint Joint;
            public SoftJointLimit LowTwist, HighTwist, Swing1, Swing2;
        }

        private struct Welded
        {
            public Rigidbody Body;
            public int SolverSteps;
            public FixedJoint Weld;   // none on the first
        }

        private static PhysicsMaterial _ice;

        private readonly List<Slid> _slid = new();
        private readonly List<Opened> _opened = new();
        private readonly List<Welded> _welded = new();

        public bool IsOn { get; private set; }

        /// <summary>Stiff and slippery from now on, as they are.</summary>
        public void Freeze(IReadOnlyList<Rigidbody> bodies, IReadOnlyList<Collider> colliders)
        {
            if (IsOn) return;
            IsOn = true;

            if (_ice == null)
                _ice = new PhysicsMaterial("Ice")
                {
                    dynamicFriction = Friction, staticFriction = Friction, bounciness = 0f,
                    frictionCombine = PhysicsMaterialCombine.Minimum, bounceCombine = PhysicsMaterialCombine.Minimum,
                };
            foreach (Collider collider in colliders)
            {
                if (collider == null || collider.isTrigger) continue;
                _slid.Add(new Slid { Collider = collider, Was = collider.sharedMaterial });
                collider.sharedMaterial = _ice;
            }

            if (bodies.Count < 2) return;
            SetSelfCollisions(false);   // a hand through a thigh would be pushed out against its weld
            for (int i = 0; i < bodies.Count; i++)
            {
                Rigidbody body = bodies[i];
                foreach (CharacterJoint joint in body.GetComponents<CharacterJoint>()) Open(joint);
                var welded = new Welded { Body = body, SolverSteps = body.solverIterations };
                body.solverIterations = SolverSteps;
                if (i > 0)
                {
                    welded.Weld = body.gameObject.AddComponent<FixedJoint>();
                    welded.Weld.connectedBody = bodies[0];
                }
                _welded.Add(welded);
            }
        }

        /// <summary>Loose again, as they were.</summary>
        public void Thaw()
        {
            if (!IsOn) return;
            IsOn = false;
            foreach (Welded welded in _welded)
            {
                if (welded.Weld != null) Object.Destroy(welded.Weld);
                if (welded.Body == null) continue;
                welded.Body.solverIterations = welded.SolverSteps;
                if (!welded.Body.isKinematic) welded.Body.WakeUp();
            }
            _welded.Clear();
            foreach (Opened opened in _opened)
            {
                if (opened.Joint == null) continue;
                opened.Joint.lowTwistLimit = opened.LowTwist;
                opened.Joint.highTwistLimit = opened.HighTwist;
                opened.Joint.swing1Limit = opened.Swing1;
                opened.Joint.swing2Limit = opened.Swing2;
            }
            if (_opened.Count > 0) SetSelfCollisions(true);
            _opened.Clear();
            foreach (Slid slid in _slid)
                if (slid.Collider != null) slid.Collider.sharedMaterial = slid.Was;
            _slid.Clear();
        }

        private void Open(CharacterJoint joint)
        {
            _opened.Add(new Opened
            {
                Joint = joint, LowTwist = joint.lowTwistLimit, HighTwist = joint.highTwistLimit,
                Swing1 = joint.swing1Limit, Swing2 = joint.swing2Limit,
            });
            joint.lowTwistLimit = Wide(joint.lowTwistLimit, -OpenAngle);
            joint.highTwistLimit = Wide(joint.highTwistLimit, OpenAngle);
            joint.swing1Limit = Wide(joint.swing1Limit, OpenAngle);
            joint.swing2Limit = Wide(joint.swing2Limit, OpenAngle);
        }

        private static SoftJointLimit Wide(SoftJointLimit limit, float angle)
        {
            limit.limit = angle;
            return limit;
        }

        private void SetSelfCollisions(bool on)
        {
            for (int i = 0; i < _slid.Count; i++)
                for (int j = i + 1; j < _slid.Count; j++)
                    if (_slid[i].Collider != null && _slid[j].Collider != null)
                        Physics.IgnoreCollision(_slid[i].Collider, _slid[j].Collider, !on);
        }
    }
}
