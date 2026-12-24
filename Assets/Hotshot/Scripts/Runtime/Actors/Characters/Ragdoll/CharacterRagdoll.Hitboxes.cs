using System.Collections.Generic;
using UnityEngine;
using Hotshot.Combat;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// Per-limb hitboxes, made at startup on every machine: a copy of each ragdoll bone's collider (hips, spine, head,
    /// upper arms, forearms, thighs, shins), plus a box for each hand and foot (the ragdoll has none there). Each is a
    /// child of its visible bone on the Hitbox layer, so it follows the animation standing and the ragdoll while down.
    /// Built in the same order on every machine, so their indexes (sent with every hit) agree.
    /// Damage by part: head, body (hips, spine), limbs (arms, hands, legs, feet). Limbs move more, and their animation
    /// differs a little between machines, so the server allows them extra slack when it checks a hit.
    /// </summary>
    public sealed partial class CharacterRagdoll
    {
        private const string HitboxLayer = "Hitbox";

        [Header("Hitboxes")]
        [Tooltip("Damage multiplier for a headshot.")]
        [SerializeField, Min(0f)] private float headDamage = 2.5f;
        [Tooltip("Damage multiplier for the hips and spine.")]
        [SerializeField, Min(0f)] private float bodyDamage = 1f;
        [Tooltip("Damage multiplier for arms, hands, legs and feet.")]
        [SerializeField, Min(0f)] private float limbDamage = 0.75f;
        [Tooltip("Extra slack (m) the server allows around the head when checking a hit. Higher = fewer real hits " +
                 "rejected on clients; lower = harder to cheat.")]
        [Unit("m")][SerializeField, Min(0f)] private float headSlack = 0.05f;
        [Tooltip("Extra slack (m) for arms, hands, legs and feet: they move most, and differ most between machines.")]
        [Unit("m")][SerializeField, Min(0f)] private float limbSlack = 0.1f;
        [Tooltip("Hand hitbox: width and thickness (m). Its length runs from the wrist to past the fingers.")]
        [Unit("m")][SerializeField, Min(0.01f)] private float handWidth = 0.08f;
        [Tooltip("Foot hitbox: width and height (m). Its length runs from the heel to past the toes.")]
        [Unit("m")][SerializeField, Min(0.01f)] private float footWidth = 0.1f;

        private int _hitboxLayer = -1;

        /// <summary>BuildPhysicsSkeleton, before the visible bones are stripped: a hitbox from each bone's collider.</summary>
        private void MakeLimbHitboxes()
        {
            _hitboxLayer = LayerMask.NameToLayer(HitboxLayer);
            if (_hitboxLayer < 0)
                Debug.LogError($"[CharacterRagdoll] {name}: there's no '{HitboxLayer}' layer, so shots can't hit this body. " +
                               "Add it in Tags and Layers.", this);

            Dictionary<Transform, HumanBodyBones> human = HumanBones();
            for (int i = 0; i < _bones.Length; i++)
            {
                Transform bone = _bones[i];
                Hitbox.BodyPart part = PartOf(bone, human);
                foreach (Collider source in bone.GetComponents<Collider>())
                {
                    GameObject go = NewHitboxObject(bone, $"Hitbox ({part})");
                    if (CopyCollider(source, go) == null)
                    {
                        Destroy(go);
                        continue;
                    }
                    go.GetComponent<Collider>().isTrigger = false;
                    Configure(go.AddComponent<Hitbox>(), part);
                }
            }
        }

        /// <summary>Awake, after the skeleton is built: hands and feet, then the Health collects them all.</summary>
        private void FinishHitboxes()
        {
            if (_animator != null && _animator.isHuman)
            {
                HandBox(HumanBodyBones.LeftHand, HumanBodyBones.LeftMiddleProximal);
                HandBox(HumanBodyBones.RightHand, HumanBodyBones.RightMiddleProximal);
                FootBox(HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes);
                FootBox(HumanBodyBones.RightFoot, HumanBodyBones.RightToes);
            }
            else
            {
                Debug.LogWarning($"[CharacterRagdoll] {name}: no humanoid Animator, so no hand or foot hitboxes.", this);
            }

            // Anything else that's a Hitbox here is left over from before (the old whole-body capsule).
            foreach (Hitbox other in GetComponentsInChildren<Hitbox>(true))
                if (other.gameObject.layer != _hitboxLayer || !other.name.StartsWith("Hitbox ("))
                    Debug.LogWarning($"[CharacterRagdoll] {name}: '{other.name}' is a Hitbox that isn't one of the limb " +
                                     "hitboxes; it would catch shots meant for them. Delete it from the prefab.", other);

            Health health = GetComponent<Health>();
            if (health != null) health.CollectHitboxes();
        }

        /// <summary>A box from the wrist to past the fingertips (twice the wrist-to-knuckle length).</summary>
        private void HandBox(HumanBodyBones handBone, HumanBodyBones knuckleBone)
        {
            Transform hand = _animator.GetBoneTransform(handBone), knuckle = _animator.GetBoneTransform(knuckleBone);
            if (hand == null) return;
            Vector3 along = knuckle != null ? knuckle.position - hand.position : Vector3.zero;
            if (along.sqrMagnitude < 1e-6f)
            {
                Debug.LogWarning($"[CharacterRagdoll] {name}: no {knuckleBone} bone, so no {handBone} hitbox.", this);
                return;
            }
            float length = along.magnitude * 2f;
            WorldBox(hand, Hitbox.BodyPart.Hand, hand.position + along.normalized * (length * 0.5f), along,
                     transform.up, new Vector3(handWidth, handWidth, length));
        }

        /// <summary>A box from a little behind the ankle to past the toes, down to about the sole.</summary>
        private void FootBox(HumanBodyBones footBone, HumanBodyBones toesBone)
        {
            Transform foot = _animator.GetBoneTransform(footBone), toes = _animator.GetBoneTransform(toesBone);
            if (foot == null) return;
            Vector3 along = toes != null ? toes.position - foot.position : Vector3.zero;
            if (along.sqrMagnitude < 1e-6f)
            {
                Debug.LogWarning($"[CharacterRagdoll] {name}: no {toesBone} bone, so no {footBone} hitbox.", this);
                return;
            }
            float back = footWidth * 0.5f, ahead = along.magnitude * 1.4f;
            Vector3 dir = along.normalized;
            Vector3 middle = foot.position + dir * ((ahead - back) * 0.5f) - transform.up * (footWidth * 0.3f);
            WorldBox(foot, Hitbox.BodyPart.Foot, middle, dir, transform.up, new Vector3(footWidth, footWidth, ahead + back));
        }

        /// <summary>A box sized and placed in the world, under a bone (whatever its scale).</summary>
        private void WorldBox(Transform bone, Hitbox.BodyPart part, Vector3 middle, Vector3 forward, Vector3 up, Vector3 size)
        {
            GameObject go = NewHitboxObject(bone, $"Hitbox ({part})");
            Transform t = go.transform;
            t.SetPositionAndRotation(middle, Quaternion.LookRotation(forward, up));
            float scale = Mathf.Max(1e-4f, Mathf.Abs(bone.lossyScale.x));   // the box is sized in its own (the bone's) units
            go.AddComponent<BoxCollider>().size = size / scale;
            Configure(go.AddComponent<Hitbox>(), part);
        }

        private GameObject NewHitboxObject(Transform bone, string objectName)
        {
            var go = new GameObject(objectName);
            if (_hitboxLayer >= 0) go.layer = _hitboxLayer;
            go.transform.SetParent(bone, false);
            return go;
        }

        private void Configure(Hitbox hitbox, Hitbox.BodyPart part)
        {
            float damage = part switch
            {
                Hitbox.BodyPart.Head => headDamage,
                Hitbox.BodyPart.Body => bodyDamage,
                _ => limbDamage,
            };
            float slack = part switch
            {
                Hitbox.BodyPart.Head => headSlack,
                Hitbox.BodyPart.Body => 0f,
                _ => limbSlack,
            };
            hitbox.Configure(part, damage, slack);
        }

        /// <summary>Each humanoid bone's transform, to tell what a ragdoll bone is.</summary>
        private Dictionary<Transform, HumanBodyBones> HumanBones()
        {
            var map = new Dictionary<Transform, HumanBodyBones>();
            if (_animator == null || !_animator.isHuman) return map;
            for (var b = HumanBodyBones.Hips; b < HumanBodyBones.LastBone; b++)
            {
                Transform t = _animator.GetBoneTransform(b);
                if (t != null) map[t] = b;
            }
            return map;
        }

        private Hitbox.BodyPart PartOf(Transform bone, Dictionary<Transform, HumanBodyBones> human)
        {
            if (!human.TryGetValue(bone, out HumanBodyBones b))
            {
                Debug.LogWarning($"[CharacterRagdoll] {name}: ragdoll bone '{bone.name}' isn't a humanoid bone, so its " +
                                 "hitbox counts as body.", this);
                return Hitbox.BodyPart.Body;
            }
            return b switch
            {
                HumanBodyBones.Head or HumanBodyBones.Neck => Hitbox.BodyPart.Head,
                HumanBodyBones.LeftUpperArm or HumanBodyBones.RightUpperArm
                    or HumanBodyBones.LeftLowerArm or HumanBodyBones.RightLowerArm
                    or HumanBodyBones.LeftShoulder or HumanBodyBones.RightShoulder => Hitbox.BodyPart.Arm,
                HumanBodyBones.LeftHand or HumanBodyBones.RightHand => Hitbox.BodyPart.Hand,
                HumanBodyBones.LeftUpperLeg or HumanBodyBones.RightUpperLeg
                    or HumanBodyBones.LeftLowerLeg or HumanBodyBones.RightLowerLeg => Hitbox.BodyPart.Leg,
                HumanBodyBones.LeftFoot or HumanBodyBones.RightFoot
                    or HumanBodyBones.LeftToes or HumanBodyBones.RightToes => Hitbox.BodyPart.Foot,
                _ => Hitbox.BodyPart.Body,
            };
        }
    }
}
