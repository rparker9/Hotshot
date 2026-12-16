using UnityEngine;
using Hotshot.Combat;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// EVERY BODY: how a character reacts to being hit (IHitReactor). Put it beside the character's Health.
    ///  - Flinch (every machine, cosmetic): the chest snaps away from the hit and springs back. A hit off-centre also
    ///    twists it. After the upper body is posed and before the eyes (CharacterRoot's frame order), so the gun and
    ///    hands follow; your own flinch is gentler (Local Player Scale), since your view rides on your head.
    ///  - Its impact (Hit Fx): blood instead of the weapon's world impact.
    ///  - Knockdown (server): the ragdoll; already down, thrown again.
    /// No animation clips: it works on any humanoid rig (bones found through the Animator).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CharacterHitReaction : MonoBehaviour, IHitReactor
    {
        [Tooltip("What a hit on this character looks and sounds like (blood).")]
        [SerializeField] private SurfaceFx hitFx;

        [Header("Flinch")]
        [Tooltip("How fast the chest is knocked away per unit of strength (a 30-damage hit is 1), degrees per second.")]
        [Unit("°/s")] [SerializeField, Min(0f)] private float kick = 260f;
        [Tooltip("How much a hit off the middle twists the chest as well, relative to the bend.")]
        [SerializeField, Min(0f)] private float twist = 3f;
        [Tooltip("Strongest single hit counted (a shotgun's pellets add up, but one huge hit doesn't fold the body).")]
        [SerializeField, Min(0f)] private float maxStrength = 3f;
        [Tooltip("Most the chest is turned, degrees.")]
        [Unit("°")] [SerializeField, Range(0f, 60f)] private float maxAngle = 20f;
        [Tooltip("How hard it springs back.")]
        [SerializeField, Min(0f)] private float stiffness = 170f;
        [Tooltip("How quickly the spring settles (lower = wobblier).")]
        [SerializeField, Min(0f)] private float damping = 15f;
        [Tooltip("Your own flinch, as a share of everyone else's: your view rides on your head.")]
        [SerializeField, Range(0f, 1f)] private float localPlayerScale = 0.3f;

        private CharacterRoot _character;
        private CharacterRagdoll _ragdoll;
        private Transform[] _spine = new Transform[0];
        private Vector3 _angle, _speed;   // world-space rotation vectors: axis × degrees, axis × degrees/s

        public SurfaceFx HitFx => hitFx;

        private void Awake()
        {
            _character = GetComponent<CharacterRoot>();
            _ragdoll = GetComponent<CharacterRagdoll>();
            if (hitFx == null) Debug.LogWarning($"[CharacterHitReaction] {name}: no Hit Fx, so hits show the weapon's world impact.", this);

            Animator animator = GetComponentInChildren<Animator>();
            if (animator == null || !animator.isHuman)
            {
                Debug.LogError($"[CharacterHitReaction] {name}: needs a humanoid Animator below it to find the spine. No flinch.", this);
                return;
            }
            var bones = new System.Collections.Generic.List<Transform>();
            foreach (HumanBodyBones b in new[] { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest })
            {
                Transform bone = animator.GetBoneTransform(b);
                if (bone != null) bones.Add(bone);
            }
            _spine = bones.ToArray();
            if (_spine.Length == 0) Debug.LogError($"[CharacterHitReaction] {name}: the rig has no spine bones. No flinch.", this);
        }

        // ============================================================
        // IHitReactor
        // ============================================================

        public void Flinch(Vector3 point, Vector3 direction, float strength)
        {
            if (_spine.Length == 0 || direction.sqrMagnitude < 1e-6f) return;
            Vector3 d = direction.normalized;
            float s = Mathf.Min(strength, maxStrength) * (_character != null && _character.IsLocal ? localPlayerScale : 1f);

            // Bend: the top goes the way the shot was travelling. Twist: an off-centre hit turns the chest about up.
            Vector3 bend = Vector3.Cross(Vector3.up, d);
            Vector3 turn = Vector3.Project(Vector3.Cross(point - _spine[0].position, d), Vector3.up) * twist;
            _speed += (bend + turn) * (kick * s);
        }

        public void ServerKnockDown(Vector3 launch, Vector3 point, Vector3 push)
        {
            if (_ragdoll == null) return;   // no ragdoll: it can't go down
            if (!_ragdoll.ServerThrowIfDown(launch)) _ragdoll.ServerKnockDown(launch, point, push);
        }

        // ============================================================
        // EVERY FRAME (CharacterRoot calls this, in its frame order; skipped while limp)
        // ============================================================

        internal void LateTick()
        {
            if (_spine.Length == 0) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);

            _speed += (-_angle * stiffness - _speed * damping) * dt;
            _angle = Vector3.ClampMagnitude(_angle + _speed * dt, maxAngle);
            float degrees = _angle.magnitude;
            if (degrees < 0.01f) return;

            // Spread over the spine: each bone turns a share and carries the ones above it.
            Quaternion step = Quaternion.AngleAxis(degrees / _spine.Length, _angle / degrees);
            foreach (Transform bone in _spine) bone.rotation = step * bone.rotation;
        }

        /// <summary>Limp: the ragdoll has the body; start still when it's back.</summary>
        internal void ResetFlinch() => _angle = _speed = Vector3.zero;
    }
}
