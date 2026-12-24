using System.Collections.Generic;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// Hands: puts the body's hands where the pose wants them, after animation. The one place hand IK happens: the
    /// pose works out WHERE the hands go; this does the arm maths (TwoBoneIK, with shoulder assist), the elbow
    /// direction, and the out-of-reach warnings. Needs a humanoid Animator below the character.
    /// Out of reach: a warning once per arm and label, and a red line in the Scene view (Gizmos on).
    /// </summary>
    public sealed partial class CharacterWeaponPose
    {
        public enum ArmSide { Right, Left }

        [Header("Hands (arm IK)")]

        [Tooltip("Empty = the first Animator below the character. Must be humanoid.")]
        [SerializeField] private Animator animator;
        [Tooltip("Where the elbows point, from each shoulder, in the body's space: x outward (mirrored for the " +
                 "left arm), y up, z forward.")]
        [SerializeField] private Vector3 elbowHint = new(0.35f, -0.6f, -0.2f);
        [Tooltip("How far the shoulders (clavicles) may turn toward a hand target that's out of the arm's reach")]
        [Unit("°")] [SerializeField, Range(0f, 45f)] private float maxShoulderAngle = 20f;
        [Tooltip("A hand further than this from its target counts as out of reach (warning + red gizmo line)")]
        [Unit("m")] [SerializeField, Min(0.001f)] private float reachTolerance = 0.01f;

        [Tooltip("Animator layer (fingers-only mask, Override) whose pose curls the fingers around the gun. " +
         "Code sets its weight from how far the gun is out.")]
        [SerializeField] private string gripLayer = "Hands";

        private int _gripLayer = -1;

        private sealed class Arm
        {
            public Transform Shoulder, Upper, Lower, Hand;
            public Vector3 Target;
            public float Miss;
            public int MissFrame = -1;
        }

        private readonly Arm _right = new();
        private readonly Arm _left = new();
        private Transform _body;
        private readonly HashSet<string> _warned = new();

        /// <summary>False (with an error logged) if the body has no humanoid arms.</summary>
        private bool ArmsReady { get; set; }

        /// <summary>The right hand bone (the gun's Hand Socket hangs under it).</summary>
        public Transform RightHand => _right.Hand;

        private void InitArms()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (animator == null || !animator.isHuman)
            {
                Debug.LogError($"[CharacterWeaponPose] {name}: needs a humanoid Animator below it. No hand IK.", this);
                return;
            }

            _body = animator.transform;
            Fill(_right, HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand);
            Fill(_left, HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand);

            if (_right.Upper == null || _right.Lower == null || _right.Hand == null
                || _left.Upper == null || _left.Lower == null || _left.Hand == null)
            {
                Debug.LogError($"[CharacterWeaponPose] {name}: the humanoid is missing arm bones. No hand IK.", this);
                return;
            }
            if (_right.Shoulder == null || _left.Shoulder == null)
                Debug.LogWarning($"[CharacterWeaponPose] {name}: the humanoid has no Shoulder bones, so no shoulder assist.", this);

            // The Animator layer that curls the fingers around the gun (Override, fingers-only mask). Code sets its weight from how far the gun is out.
            _gripLayer = animator.GetLayerIndex(gripLayer);
            if (_gripLayer < 0)
                Debug.LogError($"[CharacterWeaponPose] {name}: the Animator has no '{gripLayer}' layer, so hands stay open on the gun.", this);

            ArmsReady = true;
        }

        private void Fill(Arm arm, HumanBodyBones shoulder, HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones hand)
        {
            arm.Shoulder = animator.GetBoneTransform(shoulder);   // optional in a humanoid
            arm.Upper = animator.GetBoneTransform(upper);
            arm.Lower = animator.GetBoneTransform(lower);
            arm.Hand = animator.GetBoneTransform(hand);
        }

        /// <summary>
        /// Move a hand to a pose, blended from where the animation put it (weight 0 = untouched, 1 = exactly there).
        /// Call in LateTick, after anything that moves the spine. Returns how far the hand fell short.
        /// </summary>
        /// <param name="label">Names the target in the out-of-reach warning (e.g. the weapon), once per arm and label.</param>
        private float SolveArm(ArmSide side, Vector3 position, Quaternion rotation, float weight, string label)
        {
            if (!ArmsReady || weight <= 0f) return 0f;
            Arm arm = side == ArmSide.Right ? _right : _left;

            Vector3 pos = Vector3.Lerp(arm.Hand.position, position, weight);
            Quaternion rot = Quaternion.Slerp(arm.Hand.rotation, rotation, weight);
            float sign = side == ArmSide.Right ? 1f : -1f;
            Vector3 hint = arm.Upper.position + _body.TransformDirection(new Vector3(elbowHint.x * sign, elbowHint.y, elbowHint.z));

            arm.Target = pos;
            arm.Miss = TwoBoneIK.Solve(arm.Shoulder, arm.Upper, arm.Lower, arm.Hand, pos, rot, hint, maxShoulderAngle * weight);
            arm.MissFrame = Time.frameCount;
            /*
            if (weight >= 1f && arm.Miss > reachTolerance && _warned.Add($"{side}:{label}"))
                Debug.LogWarning($"[CharacterWeaponPose] {name}: the {side.ToString().ToLower()} hand can't reach '{label}' (short by " +
                                 $"{arm.Miss * 100f:0.#} cm). Bring the target closer to the body. Red line in the Scene view.", this);
            */
            return arm.Miss;
        }

        /// <summary>
        /// The right hand pose that puts <paramref name="socket"/> (any transform under the right hand, e.g. the
        /// gun's Hand Socket) exactly on <paramref name="pose"/>.
        /// </summary>
        private Pose RightHandPoseFor(Transform socket, Pose pose)
        {
            Transform hand = _right.Hand;
            Quaternion socketInHand = Quaternion.Inverse(hand.rotation) * socket.rotation;
            Vector3 socketOffset = Quaternion.Inverse(hand.rotation) * (socket.position - hand.position);
            Quaternion handRot = pose.rotation * Quaternion.Inverse(socketInHand);
            return new Pose(pose.position - handRot * socketOffset, handRot);
        }

        private void OnDrawGizmos()
        {
            if (!ArmsReady) return;
            Gizmos.color = Color.red;
            DrawMiss(_right);
            DrawMiss(_left);
        }

        private void DrawMiss(Arm arm)
        {
            if (Time.frameCount - arm.MissFrame <= 1 && arm.Miss > reachTolerance)
                Gizmos.DrawLine(arm.Hand.position, arm.Target);
        }

        /// <summary>Curls the fingers (the grip layer) as far as the gun is out. Applies from the next animation update.</summary>
        private void ApplyGrip()
        {
            if (_gripLayer >= 0) animator.SetLayerWeight(_gripLayer, Mathf.SmoothStep(0f, 1f, _out));
        }
    }
}
