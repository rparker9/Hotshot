using UnityEngine;
using Hotshot.World;

namespace Hotshot.Characters
{
    /// <summary>
    /// The physics skeleton: a separate, invisible copy of the ragdoll, outside the character.
    ///
    /// The Ragdoll Wizard's rigidbodies, colliders and joints on the visible bones are the authoring data. When the
    /// character is created they're copied onto new objects under "{character} Ragdoll" (in the scene, not under the
    /// character) and removed from the visible bones. So the visible skeleton is only ever posed (by the Animator, or
    /// by copying), and the physics bodies never live under anything that moves on its own: the root following
    /// the body, or the network moving it, can't disturb them. It's the usual structure for animated ragdolls,
    /// and the base for active (euphoria-style) ragdolls later, where the physics skeleton chases the animation.
    ///
    /// Up: the physics skeleton is switched off (costs nothing). Down (server only): it's put exactly on the
    /// visible pose, switched on and launched; every frame the visible bones copy it. Clients never switch it on:
    /// they pose the visible bones from the network.
    /// </summary>
    public sealed partial class CharacterRagdoll
    {
        private Transform[] _bones = new Transform[0];      // visible ragdoll bones (pelvis first, parents before children)
        private Rigidbody[] _phys = new Rigidbody[0];        // their physics copies, same order
        private Collider[] _physColliders = new Collider[0];
        private Transform _physRoot;

        private Rigidbody PhysPelvis => _phys[0];
        private bool PhysicsOn => _physRoot != null && _physRoot.gameObject.activeSelf;

        // ============================================================
        // BUILD (once, in Awake)
        // ============================================================

        /// <summary>Copy the wizard's ragdoll off the visible bones into the physics skeleton. False = no ragdoll.</summary>
        private bool BuildPhysicsSkeleton(Rigidbody[] authored, int layer)
        {
            int n = authored.Length;
            _bones = new Transform[n];
            _phys = new Rigidbody[n];

            _physRoot = new GameObject($"{name} Ragdoll").transform;
            _physRoot.gameObject.SetActive(false);   // off until knocked down
            _physRoot.gameObject.AddComponent<BodyLink>().Body = this;   // it isn't under the character: what's hit is us

            // Bodies and colliders. Flat under the root, in world space; the joints hold them together.
            var colliders = new System.Collections.Generic.List<Collider>();
            for (int i = 0; i < n; i++)
            {
                Transform bone = authored[i].transform;
                _bones[i] = bone;

                var go = new GameObject(bone.name);
                if (layer >= 0) go.layer = layer;
                Transform t = go.transform;
                t.SetParent(_physRoot, false);
                t.SetPositionAndRotation(bone.position, bone.rotation);
                t.localScale = bone.lossyScale;   // so collider sizes and joint anchors copy as they are

                _phys[i] = CopyBody(authored[i], go);
                foreach (Collider source in bone.GetComponents<Collider>())
                {
                    Collider copy = CopyCollider(source, go);
                    if (copy != null) colliders.Add(copy);
                }
            }
            _physColliders = colliders.ToArray();

            // Joints, once every body exists to connect to.
            for (int i = 0; i < n; i++)
            {
                foreach (Joint source in _bones[i].GetComponents<Joint>())
                {
                    if (source is CharacterJoint cj) CopyJoint(cj, _phys[i].gameObject);
                    else Debug.LogError($"[CharacterRagdoll] {name}: {source.GetType().Name} on {_bones[i].name} isn't " +
                                        "supported (the Ragdoll Wizard makes CharacterJoints). Skipped.", this);
                }
            }

            // Per-limb hitboxes from the same colliders (CharacterRagdoll.Hitboxes.cs), before they go.
            MakeLimbHitboxes();

            // Strip the visible skeleton: it's only posed from now on. Right away (not at the end of the frame), and
            // joints first: Unity won't remove a Rigidbody while a joint still needs it.
            for (int i = 0; i < n; i++)
                foreach (Joint j in _bones[i].GetComponents<Joint>()) DestroyImmediate(j);
            for (int i = 0; i < n; i++)
            {
                foreach (Collider c in _bones[i].GetComponents<Collider>()) DestroyImmediate(c);
                DestroyImmediate(authored[i]);
            }
            return true;
        }

        private Rigidbody CopyBody(Rigidbody source, GameObject target)
        {
            Rigidbody body = target.AddComponent<Rigidbody>();
            body.mass = source.mass;
            body.linearDamping = source.linearDamping;
            body.angularDamping = source.angularDamping;
            body.useGravity = source.useGravity;
            body.collisionDetectionMode = source.collisionDetectionMode;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.maxAngularVelocity = 30f;   // Unity's default (7 rad/s) would cap the tumble and the flailing
            body.isKinematic = false;
            return body;
        }

        private Collider CopyCollider(Collider source, GameObject target)
        {
            Collider copy;
            switch (source)
            {
                case CapsuleCollider c:
                    var cap = target.AddComponent<CapsuleCollider>();
                    cap.center = c.center; cap.radius = c.radius; cap.height = c.height; cap.direction = c.direction;
                    copy = cap;
                    break;
                case BoxCollider b:
                    var box = target.AddComponent<BoxCollider>();
                    box.center = b.center; box.size = b.size;
                    copy = box;
                    break;
                case SphereCollider s:
                    var sphere = target.AddComponent<SphereCollider>();
                    sphere.center = s.center; sphere.radius = s.radius;
                    copy = sphere;
                    break;
                default:
                    Debug.LogError($"[CharacterRagdoll] {name}: {source.GetType().Name} on {source.name} isn't supported " +
                                   "(capsule, box, sphere). Skipped.", this);
                    return null;
            }
            copy.sharedMaterial = source.sharedMaterial;
            copy.isTrigger = source.isTrigger;
            return copy;
        }

        private void CopyJoint(CharacterJoint source, GameObject target)
        {
            int connected = System.Array.IndexOf(_bones, source.connectedBody != null ? source.connectedBody.transform : null);
            if (connected < 0)
            {
                Debug.LogError($"[CharacterRagdoll] {name}: the joint on {source.name} connects to something outside the " +
                               "ragdoll. Skipped.", this);
                return;
            }

            CharacterJoint joint = target.AddComponent<CharacterJoint>();
            // The connected anchor is worked out when the skeleton switches on, from the pose it's put in: the
            // visible pose, whose bone lengths never change, so it always matches the wizard's.
            joint.autoConfigureConnectedAnchor = true;
            joint.connectedBody = _phys[connected];
            joint.anchor = source.anchor;
            joint.axis = source.axis;
            joint.swingAxis = source.swingAxis;
            joint.lowTwistLimit = source.lowTwistLimit;
            joint.highTwistLimit = source.highTwistLimit;
            joint.swing1Limit = source.swing1Limit;
            joint.swing2Limit = source.swing2Limit;
            joint.twistLimitSpring = source.twistLimitSpring;
            joint.swingLimitSpring = source.swingLimitSpring;
            joint.enableProjection = source.enableProjection;
            joint.projectionDistance = source.projectionDistance;
            joint.projectionAngle = source.projectionAngle;
            joint.enablePreprocessing = source.enablePreprocessing;
            joint.enableCollision = source.enableCollision;
            joint.breakForce = source.breakForce;
            joint.breakTorque = source.breakTorque;
            joint.massScale = source.massScale;
            joint.connectedMassScale = source.connectedMassScale;
        }

        // ============================================================
        // ON AND OFF (server)
        // ============================================================

        /// <summary>
        /// Put the physics skeleton exactly on the visible pose, switch it on, launch it.
        ///
        /// Every bone gets the same launch, plus:
        ///   - a tumble: the whole body spins as if pushed at the impact point (below the middle: the legs go
        ///     out from under; the spin is about the horizontal axis across the push);
        ///   - flailing: each limb gets a small random velocity and spin of its own.
        /// With the same velocity everywhere and nothing else, a limp body flies as one stiff piece in the pose it
        /// was hit in until it lands (that's what free fall does).
        /// </summary>
        private void PhysicsOnAt(Vector3 launch, Vector3 impactPoint, Vector3 push)
        {
            for (int i = 0; i < _bones.Length; i++)
                _phys[i].transform.SetPositionAndRotation(_bones[i].position, _bones[i].rotation);
            _physRoot.gameObject.SetActive(true);   // the bodies start where their transforms are

            // Centre of mass of the pose we start in.
            Vector3 com = Vector3.zero;
            float mass = 0f;
            for (int i = 0; i < _bones.Length; i++)
            {
                com += _bones[i].position * _phys[i].mass;
                mass += _phys[i].mass;
            }
            com = mass > 0f ? com / mass : pelvis.position;

            // Tumble: a push at height h below the middle, along flat direction d, spins about d x up.
            Vector3 flatPush = Vector3.ProjectOnPlane(push, Vector3.up);
            Vector3 tumble = Vector3.zero;
            if (flatPush.sqrMagnitude > 1e-4f)
            {
                float below = Mathf.Sign(com.y - impactPoint.y);   // pushed below the middle: legs lead
                float rate = Mathf.Min(maxTumble, tumblePerSpeed * flatPush.magnitude);
                tumble = Vector3.Cross(flatPush.normalized, Vector3.up) * (rate * below);
            }

            float flail = flailPerSpeed * launch.magnitude;
            for (int i = 0; i < _phys.Length; i++)
            {
                Rigidbody body = _phys[i];
                Vector3 offset = _bones[i].position - com;
                Vector3 v = launch + Vector3.Cross(tumble, offset);
                Vector3 w = tumble;
                if (i > 0 && !_frozen)   // the pelvis carries the body; the limbs flail around it (not a statue's)
                {
                    v += Random.onUnitSphere * flail;
                    w += Random.onUnitSphere * flailSpin;
                }
                body.linearVelocity = v;
                body.angularVelocity = w;
            }
        }

        private void PhysicsOff()
        {
            _ice.Thaw();   // while it's still there to undo
            if (_physRoot != null) _physRoot.gameObject.SetActive(false);
        }

        /// <summary>Server, every frame while down: the visible bones take the physics pose (pelvis placed, the rest turned).</summary>
        private void CopyPhysicsToBones()
        {
            _bones[0].SetPositionAndRotation(_phys[0].transform.position, _phys[0].transform.rotation);
            for (int i = 1; i < _bones.Length; i++) _bones[i].rotation = _phys[i].transform.rotation;
        }

        private void DestroyPhysicsSkeleton()
        {
            if (_physRoot != null) Destroy(_physRoot.gameObject);
            _physRoot = null;
        }
    }
}
