using UnityEngine;
using Hotshot.Core;
using Hotshot.World;

namespace Hotshot.Characters
{
    /// <summary>
    /// SERVER: frozen solid (Elements.Ice.cs). They go down like in any knockdown, but as a statue: the physics skeleton is
    /// welded in the pose they had, slides, and topples the way they were going. Everyone else plays back its pose as usual,
    /// so nothing more is sent. Already down (or dead), they stiffen as they lie. Getting up: they finish, then fall.
    /// They stay down until they thaw, then get up like from any other fall.
    /// </summary>
    public sealed partial class CharacterRagdoll
    {
        [Header("Frozen")]
        [Tooltip("How fast (rad/s) someone frozen on their feet starts to topple, the way they were going. Higher = over sooner.")]
        [Unit("rad/s")][SerializeField, Min(0f)] private float frozenTopple = 1.2f;

        private readonly FrozenBodies _ice = new();
        private bool _frozen;   // server: Elements says so

        public void ServerSetFrozen(bool frozen)
        {
            if (!_ready || !RequireServer()) return;
            _frozen = frozen;
        }

        /// <summary>SERVER, every physics step while up: frozen, they go over, stiff.</summary>
        private void FallIfFrozen()
        {
            if (!_frozen || _player.IsSeated) return;
            Vector3 going = StandingVelocity();
            ServerKnockDown(going, Center, Vector3.zero);
            if (_phase != Phase.Down) return;
            Vector3 way = Vector3.ProjectOnPlane(going, Vector3.up);
            way = way.magnitude > 0.5f ? way.normalized : transform.forward;
            JointedPush.Spin(_phys, Vector3.Cross(Vector3.up, way) * frozenTopple);
        }

        /// <summary>SERVER, every physics step, after the phases: the physics skeleton is stiff exactly while it's on and frozen.</summary>
        private void MatchIce()
        {
            bool stiff = _frozen && IsLimp;
            if (stiff == _ice.IsOn) return;
            if (stiff) _ice.Freeze(_phys, _physColliders);
            else _ice.Thaw();
        }
    }
}
