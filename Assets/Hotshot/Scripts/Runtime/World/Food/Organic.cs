using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// Food: anything a claimant can eat carries one. How much it's worth (biomass), how far off it can be sensed, and
    /// where it is (for a ragdoll, the part that actually moves).
    ///
    /// A character (or anything whose body isn't simply its own Rigidbodies) has an IFoodBody beside this, which says
    /// where it is, what to drag it by, and hears when it's held (CharacterFood knocks it down and keeps it down).
    ///
    /// Every enabled one is in All, on every machine; only the server's claimants read it. Being eaten (ServerBite) is
    /// the server's business too: when nothing is left it's despawned for everyone. Needs a NetworkObject, so claimants
    /// can tell the others what they're eating.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Organic : MonoBehaviour
    {
        private static readonly List<Organic> _all = new();

        [Tooltip("How much it's worth eating. A body is about 20; the cursed cargo will be far more.")]
        [Min(0.1f)][SerializeField] private float biomass = 20f;
        [Tooltip("How far off a claimant can sense it. Strong food carries further.")]
        [Unit("m")][Min(1f)][SerializeField] private float senseRange = 60f;
        [Tooltip("Where it is: the part that moves (a ragdoll's hips). Empty: this object.")]
        [SerializeField] private Transform center;

        /// <summary>Every enabled piece of food.</summary>
        public static IReadOnlyList<Organic> All => _all;

        public float Biomass => biomass;
        public float SenseRange => senseRange;
        /// <summary>The part that moves: what a claimant goes to.</summary>
        public Transform CenterTransform => FoodBody != null ? FoodBody.Center : center != null ? center : transform;
        public Vector3 Center => CenterTransform.position;
        /// <summary>The Rigidbody to drag it by (the center's), or null if it can't be dragged right now.</summary>
        public Rigidbody CenterBody =>
            FoodBody != null ? FoodBody.DragBody : _body != null ? _body : (_body = CenterTransform.GetComponentInParent<Rigidbody>());
        public NetworkObject NetworkObject => _net != null ? _net : (_net = GetComponent<NetworkObject>());
        /// <summary>The mass of all of it (kg): every Rigidbody in it, a ragdoll's limbs included.</summary>
        public float TotalMass
        {
            get
            {
                if (FoodBody != null) return Mathf.Max(FoodBody.Mass, 1f);
                if (_totalMass > 0f) return _totalMass;
                foreach (Rigidbody rb in GetComponentsInChildren<Rigidbody>()) _totalMass += rb.mass;
                return _totalMass = Mathf.Max(_totalMass, 1f);
            }
        }

        /// <summary>Frozen solid: it can't be eaten until it thaws. Every machine.</summary>
        public bool IsFrozen => _elements != null && _elements.IsFrozen;

        /// <summary>What it really is, if it's more than a prop (a character), or null.</summary>
        public IFoodBody FoodBody { get; private set; }

        private Rigidbody _body;
        private NetworkObject _net;
        private Elements _elements;
        private float _totalMass;

        private void Awake()
        {
            FoodBody = GetComponent<IFoodBody>();
            _elements = GetComponent<Elements>();   // missing: Elements.Of says so
            if (NetworkObject == null)
                Debug.LogError($"[Organic] {name}: no NetworkObject on the same object, so claimants can't show they're eating it.", this);
            if (FoodBody == null && CenterBody == null)
                Debug.LogError($"[Organic] {name}: no Rigidbody on Center (or above it), so it can't be dragged.", this);
        }

        /// <summary>SERVER, every frame a claimant's tentacles have hold of it: from this point (its knot).</summary>
        public void ServerHeld(Vector3 by) => FoodBody?.ServerHeld(by);

        /// <summary>
        /// SERVER: take a bite, up to what's left. Returns how much was taken. Eaten to nothing, it's gone for everyone.
        /// </summary>
        public float ServerBite(float amount)
        {
            float taken = Mathf.Clamp(amount, 0f, biomass);
            biomass -= taken;
            if (biomass > 0f) return taken;

            enabled = false;   // out of the registry at once, before the despawn lands
            if (NetworkObject != null && NetworkObject.IsSpawned) NetworkObject.Despawn(true);
            else Destroy(gameObject);
            return taken;
        }

        private void OnEnable() => _all.Add(this);
        private void OnDisable() => _all.Remove(this);

        // With domain reload off, statics survive between plays.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _all.Clear();

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.5f, 0.8f, 0.2f);
            Gizmos.DrawWireSphere(Center, senseRange);
        }
    }
}
