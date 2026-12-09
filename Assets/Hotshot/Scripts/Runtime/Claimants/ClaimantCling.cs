using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Where each hand goes off the ground: trailing then grabbing in a leap, holding the vehicle (or flailing
    /// once it loses its grip), and thrown about in a tumble.
    /// Partner to ClaimantGait, which is where the hands go on the ground.
    /// </summary>
    public sealed class ClaimantCling
    {
        private const float Stretched = 0.7f;   // share of its length at which a hand looks for a nearer grip

        private sealed class Hold
        {
            public bool Chosen, Attached;
            public Vector3 Grip;    // in the vehicle's space
            public float Wobble;
        }

        private readonly Vector3[] _shoulders;
        private readonly Hold[] _holds;
        private readonly ClaimantGrips _grips;
        private readonly List<Vector3> _taken = new();

        /// <param name="shoulders">Where each arm starts, in the body's space.</param>
        public ClaimantCling(Vector3[] shoulders, ClaimantGrips grips)
        {
            _shoulders = shoulders;
            _grips = grips;
            _holds = new Hold[shoulders.Length];
            for (int i = 0; i < _holds.Length; i++) _holds[i] = new Hold { Wobble = i * 1.7f };
        }

        /// <summary>Let go of everything.</summary>
        public void Release()
        {
            foreach (Hold hold in _holds) hold.Chosen = hold.Attached = false;
        }

        /// <summary>This hand has something else to do.</summary>
        public void Release(int index) => _holds[index].Chosen = _holds[index].Attached = false;

        /// <summary>Trail behind, spread wide, then grab.</summary>
        public void Leap(int index, ClaimantArm arm, ClaimantMotor motor)
        {
            Transform vehicle = motor.Vehicle;
            if (motor.LeapProgress < 0.6f)
            {
                Vector3 trail = vehicle.forward * (-0.85f * arm.Length)
                              + vehicle.right * (_shoulders[index].x * 1.6f) + Vector3.down * 0.3f;
                arm.ReachFor(arm.Root + trail, 11f);
                return;
            }

            Hold hold = _holds[index];
            if (!hold.Chosen) Take(index, FindGrip(index, motor.LeapTo, motor.LeapTo + motor.Lie * _shoulders[index], arm.Length, motor));

            Vector3 grip = vehicle.TransformPoint(hold.Grip);
            if (motor.LeapProgress < 0.82f)
            {
                Vector3 wide = (grip + motor.Outward * 0.7f + Vector3.up * 0.5f - arm.Root).normalized;
                arm.ReachFor(arm.Root + wide * (arm.Length * 0.95f), 22f);
            }
            else arm.ReachFor(grip, 42f);
        }

        /// <summary>Lost its grip: the hand flails.</summary>
        public void Flail(int index, ClaimantArm arm, ClaimantMotor motor, float dt)
        {
            Release(index);
            Hold hold = _holds[index];
            hold.Wobble += dt * (8f + index);
            Vector3 flail = motor.Outward * (0.6f + 0.5f * Mathf.Sin(hold.Wobble))
                          + Vector3.up * (0.8f * Mathf.Sin(hold.Wobble * 0.7f + index) - 0.1f)
                          + motor.Vehicle.forward * (0.4f * Mathf.Cos(hold.Wobble) - 0.7f * arm.Length);
            arm.ReachFor(arm.Root + flail, 12f);
        }

        /// <summary>The hand has hold of the vehicle.</summary>
        public bool IsAttached(int index) => _holds[index].Attached;

        /// <summary>
        /// Hold on to the vehicle. When the body has climbed away from a grip, the hand lets go and takes one
        /// further along, but only one hand at a time: hand over hand.
        /// </summary>
        public void Cling(int index, ClaimantArm arm, ClaimantMotor motor)
        {
            Hold hold = _holds[index];
            Transform vehicle = motor.Vehicle;

            Vector3 body = vehicle.InverseTransformPoint(motor.transform.position);
            Vector3 shoulder = vehicle.InverseTransformPoint(arm.Root);

            float stretch = hold.Chosen ? Vector3.Distance(hold.Grip, shoulder) : float.MaxValue;
            bool outOfReach = stretch > arm.Length;
            bool couldMove = hold.Attached && stretch > arm.Length * Stretched && !AnyoneReaching(index, motor);
            if (outOfReach || couldMove)
            {
                // Only worth letting go for a grip that's really closer, or it would fidget.
                Vector3 better = FindGrip(index, body, shoulder, arm.Length, motor);
                if (outOfReach || Vector3.Distance(better, shoulder) < stretch - 0.2f) Take(index, better);
            }

            Vector3 grip = vehicle.TransformPoint(hold.Grip);
            if (!hold.Attached && Vector3.Distance(arm.Hand, grip) < 0.1f) hold.Attached = true;
            if (hold.Attached) arm.Place(grip);
            else arm.ReachFor(grip, 24f);
        }

        public void Tumble(int index, ClaimantArm arm, ClaimantMotor motor, Quaternion body, float dt)
        {
            Hold hold = _holds[index];
            Vector3 shoulder = _shoulders[index];
            hold.Wobble += dt * (9f + index);

            Vector3 way = new(Mathf.Sign(shoulder.x), 0.9f * Mathf.Sin(hold.Wobble),
                              shoulder.z * 2f + 0.5f * Mathf.Cos(hold.Wobble * 1.3f));
            Vector3 point = arm.Root + body * way.normalized * (arm.Length * 0.8f);
            point.y = Mathf.Max(point.y, motor.Ground(point).y + 0.05f);
            arm.ReachFor(point, 13f);
        }

        /// <summary>Another holding hand is between grips.</summary>
        private bool AnyoneReaching(int index, ClaimantMotor motor)
        {
            for (int i = 0; i < _holds.Length; i++)
                if (i != index && motor.Jobs[i].Kind == JobKind.Hold && !_holds[i].Attached) return true;
            return false;
        }

        /// <summary>
        /// A grip for this arm: toward the surface nearest the body, front arms forward along it, back arms back,
        /// alternately to either side (high and low, on a wall), and further the way it's climbing. Everything is in
        /// the vehicle's space.
        /// </summary>
        private Vector3 FindGrip(int index, Vector3 body, Vector3 shoulder, float length, ClaimantMotor motor)
        {
            _taken.Clear();
            for (int i = 0; i < _holds.Length; i++)
                if (i != index && _holds[i].Chosen) _taken.Add(_holds[i].Grip);

            Vector3 toSurface = (_grips.Nearest(body) - body).normalized;
            Vector3 along = motor.Lie * Vector3.forward;
            Vector3 across = Vector3.Cross(toSurface, along);

            Vector3 near = shoulder + toSurface * 0.7f + motor.Heading
                         + along * (_shoulders[index].z * length)
                         + across * (index % 2 == 0 ? 0.5f : -0.5f);
            Vector3 grip = _grips.Find(near, _taken);

            // Past the end of this arm: whatever is nearest its shoulder instead.
            return Vector3.Distance(grip, shoulder) < length * 0.95f ? grip : _grips.Find(shoulder, _taken);
        }

        private void Take(int index, Vector3 grip)
        {
            Hold hold = _holds[index];
            hold.Grip = grip;
            hold.Chosen = true;
            hold.Attached = false;
        }
    }
}