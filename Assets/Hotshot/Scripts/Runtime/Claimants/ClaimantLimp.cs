using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Where each hand goes once it's dead: nowhere on purpose. They fly on with whatever speed they had, drop, drag
    /// behind the body and come to rest. Partner to ClaimantGait and ClaimantCling, which are the hands alive.
    /// </summary>
    public sealed class ClaimantLimp
    {
        private const float Slack = 0.95f;     // share of its length an arm can be pulled out to
        private const float Scatter = 4f;      // m/s: no two hands fall alike

        private readonly Vector3[] _hands, _velocities;
        private readonly bool[] _limp;

        public ClaimantLimp(int arms)
        {
            _hands = new Vector3[arms];
            _velocities = new Vector3[arms];
            _limp = new bool[arms];
        }

        public void Move(int index, ClaimantArm arm, ClaimantMotor motor, float dt)
        {
            if (!_limp[index])
            {
                _limp[index] = true;
                _hands[index] = arm.Hand;
                _velocities[index] = motor.Velocity + Random.insideUnitSphere * Scatter;
            }

            SeveredArm.FallToGround(ref _hands[index], ref _velocities[index], motor.GroundLayers, dt);

            // The body drags it along by the shoulder.
            Vector3 along = _hands[index] - arm.Root;
            float most = arm.Length * Slack;
            if (along.magnitude > most)
            {
                Vector3 way = along.normalized;
                _hands[index] = arm.Root + way * most;
                float parting = Vector3.Dot(_velocities[index] - motor.Velocity, way);
                if (parting > 0f) _velocities[index] -= way * parting;
            }
            arm.Place(_hands[index]);
        }
    }
}