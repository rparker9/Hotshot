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
        public ClaimantCling(Vector3[] shoulders, Transform vehicle)
        {
            _shoulders = shoulders;
            _grips = new ClaimantGrips(vehicle);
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
            if (!hold.Chosen) Choose(index, motor.ClingAt + _shoulders[index], arm.Length, motor);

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

        /// <summary>Hold on to the vehicle, finding a new grip if there's none or it's out of reach.</summary>
        public void Cling(int index, ClaimantArm arm, ClaimantMotor motor)
        {
            Hold hold = _holds[index];
            Transform vehicle = motor.Vehicle;

            bool tooFar = hold.Chosen && Vector3.Distance(vehicle.TransformPoint(hold.Grip), arm.Root) > arm.Length;
            if (!hold.Chosen || tooFar)
                Choose(index, vehicle.InverseTransformPoint(arm.Root), arm.Length, motor);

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

        /// <summary>Pick a grip toward the vehicle: front arms forward, back arms back, alternately high and low.</summary>
        private void Choose(int index, Vector3 shoulder, float length, ClaimantMotor motor)
        {
            _taken.Clear();
            for (int i = 0; i < _holds.Length; i++)
                if (i != index && _holds[i].Chosen) _taken.Add(_holds[i].Grip);

            Vector3 near = shoulder + new Vector3(
                -0.7f * Mathf.Sign(motor.ClingAt.x),
                index % 2 == 0 ? 0.5f : -0.5f,
                _shoulders[index].z * length);

            Hold hold = _holds[index];
            hold.Grip = _grips.Find(near, _taken);
            hold.Chosen = true;
            hold.Attached = false;
        }
    }
}