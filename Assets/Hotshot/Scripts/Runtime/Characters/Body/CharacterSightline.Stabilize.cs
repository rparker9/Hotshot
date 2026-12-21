using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// Stabilization, like a chicken's head: on foot, the eyes hold their place in the world while the body bounces under
    /// them, up to the neck's reach, then catch up with a soft spring. Everything that follows the eyes gets it: your
    /// camera, the gun and hands (CharacterWeaponPose), the EyePoint (shots, reach). The visible head still bobs with its
    /// animation; only what's placed from the eyes stops copying it.
    ///   - Up and down and side to side only; forward and back follow the head exactly (holding there would feel like
    ///     input lag). Nothing turns: the aim comes from CharacterAim, not the head.
    ///   - Footsteps, strafe blends, a deck's suspension and small bumps stay inside the reach: absorbed.
    ///   - Stairs, crouching, ramps and landings go past it: the eyes trail at the edge of the reach, then catch up,
    ///     which gives a damped dip on landing.
    /// Every machine does it for every body, from the same head, so they agree closely (as with the eye smoothing).
    /// Off in seats (the ride is meant to be felt) and while knocked down or getting up.
    /// </summary>
    public sealed partial class CharacterSightline
    {
        [Header("Stabilization (on foot)")]
        [Tooltip("Hold the eyes steady while the body bounces under them. Off = the eyes sit on the head.")]
        [SerializeField] private bool stabilize = true;
        [Tooltip("How far (m) the eyes may stay above or below the head. Higher = absorbs bigger bounces (footsteps, " +
                 "deck bumps), but trails further on stairs and landings.")]
        [Unit("m")][SerializeField, Min(0f)] private float verticalReach = 0.06f;
        [Tooltip("How far (m) the eyes may stay to either side of the head. Higher = absorbs more step sway and strafe jerk.")]
        [Unit("m")][SerializeField, Min(0f)] private float sidewaysReach = 0.03f;
        [Tooltip("How long (s) the eyes take to catch up with the head. Higher = steadier and floatier; lower = " +
                 "tighter, more of the bounce comes through.")]
        [Unit("s")][SerializeField, Min(0.01f)] private float catchUpTime = 0.15f;

        private const float StabilizeResetDistance = 1f;   // m: the head jumped this far (teleport, respawn): start over

        private float _holdUp, _holdSide;           // the eyes' offset from the head: up, and to the right (m)
        private float _holdUpSpeed, _holdSideSpeed; // their rates of change (SmoothDamp)
        private Vector3 _lastHead;
        private bool _holding;                      // false = start over at the head next frame

        /// <summary>
        /// Every frame: where the eyes go, given where the head puts them. The offset they keep: held in the world (the
        /// body moves under it), eased back toward zero, never past the reach.
        /// </summary>
        private Vector3 Stabilized(Vector3 onHead, float dt)
        {
            bool on = stabilize && !_player.IsSeated && (_player.Ragdoll == null || !_player.Ragdoll.IsDown);
            if (!on || !_holding || (onHead - _lastHead).sqrMagnitude > StabilizeResetDistance * StabilizeResetDistance)
            {
                _holdUp = _holdSide = _holdUpSpeed = _holdSideSpeed = 0f;
                _lastHead = onHead;
                _holding = on;
                return onHead;
            }

            // Flat right, from the aim's yaw (so looking up or down doesn't change what "sideways" is).
            Vector3 right = Vector3.ProjectOnPlane(AimRotation * Vector3.right, Vector3.up);
            right = right.sqrMagnitude > 1e-6f ? right.normalized : transform.right;

            // The head moved; the eyes stay where they were in the world, so their offset changes by the opposite.
            Vector3 moved = onHead - _lastHead;
            _lastHead = onHead;
            _holdUp -= moved.y;
            _holdSide -= Vector3.Dot(moved, right);

            // Then eased back toward the head, and kept within the neck's reach.
            _holdUp = Mathf.SmoothDamp(_holdUp, 0f, ref _holdUpSpeed, catchUpTime, Mathf.Infinity, dt);
            _holdSide = Mathf.SmoothDamp(_holdSide, 0f, ref _holdSideSpeed, catchUpTime, Mathf.Infinity, dt);
            Reach(ref _holdUp, ref _holdUpSpeed, verticalReach);
            Reach(ref _holdSide, ref _holdSideSpeed, sidewaysReach);

            return onHead + Vector3.up * _holdUp + right * _holdSide;
        }

        /// <summary>At the edge of the reach the neck is stretched: the eyes move with the body, and stop easing outward.</summary>
        private static void Reach(ref float offset, ref float speed, float reach)
        {
            if (offset > reach) { offset = reach; if (speed > 0f) speed = 0f; }
            else if (offset < -reach) { offset = -reach; if (speed < 0f) speed = 0f; }
        }

        /// <summary>F3, the character's sheet: how far the eyes are held from the head.</summary>
        internal void DebugRows(DebugSheet sheet)
        {
            if (!IsReady) return;
            if (!stabilize)
            {
                sheet.Row("Stabilize", "off");
                return;
            }
            if (!_holding)
            {
                sheet.Row("Stabilize", _player.IsSeated ? "off (seated)" : "off (down)");
                return;
            }
            bool atEdge = Mathf.Abs(_holdUp) >= verticalReach - 1e-4f || Mathf.Abs(_holdSide) >= sidewaysReach - 1e-4f;
            sheet.Row("Stabilize", $"up {_holdUp * 100f:+0.0;-0.0} cm, side {_holdSide * 100f:+0.0;-0.0} cm" +
                                   (atEdge ? " (at reach)" : ""), atEdge ? DebugStyle.Warn : (Color?)null);
        }
    }
}
