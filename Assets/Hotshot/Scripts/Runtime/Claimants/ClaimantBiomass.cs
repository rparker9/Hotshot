using Unity.Netcode;
using UnityEngine;
using Hotshot.World;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Biomass, the one currency: how much it's made of (Amount: its body, health and tentacles all follow from it), and
    /// the food it's taking in (Meal, and whether its tentacles are Dragging it). Eating adds to it; losing a tentacle
    /// takes from it (ClaimantGrowth). The server decides; only these three are synced.
    ///
    /// Every machine drags its own copy of the food in (FixedUpdate), like the body itself; the server also feels the
    /// pull back on the claimant, so heavy food anchors it.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ClaimantBiomass : NetworkBehaviour
    {
        private const float DragStiffness = 25f, DragDamping = 10f;   // critically damped: food comes in without bouncing

        private readonly NetworkVariable<float> _netAmount = new(0f);
        private readonly NetworkVariable<NetworkObjectReference> _netMeal = new();
        private readonly NetworkVariable<bool> _netDragging = new(false);

        private ClaimantMotor _motor;
        private ClaimantMass _mass;
        private float _amount = -1f;   // server; -1: Starting Biomass, until it's set up or eats
        private Vector3 _knotBefore;

        /// <summary>How much it's made of. The server decides.</summary>
        public float Amount => IsServer || !IsSpawned ? ServerAmount : _netAmount.Value;
        /// <summary>The food it's working on, or null. The server decides (Feed).</summary>
        public Organic Meal { get; private set; }
        /// <summary>Its tentacles have hold of the Meal and are dragging it in. The server decides (Feed).</summary>
        public bool Dragging { get; private set; }

        private ClaimantProfile Profile => _motor.Profile;
        private float ServerAmount => _amount > 0f ? _amount : Profile.growth.startingBiomass;

        private void Awake()
        {
            _motor = GetComponent<ClaimantMotor>();
            _mass = GetComponent<ClaimantMass>();
            if (_motor == null || _mass == null)
            {
                Debug.LogError($"[ClaimantBiomass] {name}: needs a ClaimantMotor and a ClaimantMass beside it. Disabled.", this);
                enabled = false;
            }
        }

        /// <summary>SERVER, before it spawns: how much it starts with (0 or less: Starting Biomass).</summary>
        public void ServerSetUp(float amount)
        {
            if (IsSpawned)
            {
                Debug.LogError($"[ClaimantBiomass] {name}: ServerSetUp has to come before it spawns.", this);
                return;
            }
            if (amount > 0f) _amount = Clamp(amount);
        }

        /// <summary>SERVER: it has gained (eaten) or lost (cut off) this much. Kept within Min and Max Biomass.</summary>
        public void ServerAdd(float amount)
        {
            if (!RequireServer()) return;
            _amount = Clamp(ServerAmount + amount);
        }

        /// <summary>SERVER: the food it's working on (null: none), and whether its tentacles have hold of it.</summary>
        public void ServerSetMeal(Organic meal, bool dragging)
        {
            if (!RequireServer()) return;
            Meal = meal;
            Dragging = meal != null && dragging;

            NetworkObjectReference sent = default;   // only changes are sent
            if (Meal != null && Meal.NetworkObject != null && Meal.NetworkObject.IsSpawned) sent = new NetworkObjectReference(Meal.NetworkObject);
            if (!sent.Equals(_netMeal.Value)) _netMeal.Value = sent;
            if (_netDragging.Value != Dragging) _netDragging.Value = Dragging;
        }

        private float Clamp(float amount) => Mathf.Clamp(amount, Profile.growth.minBiomass, Profile.growth.maxBiomass);

        private bool RequireServer()
        {
            if (IsServer) return true;
            Debug.LogError($"[ClaimantBiomass] {name}: only the server changes its biomass.", this);
            return false;
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer) _netAmount.Value = ServerAmount;
        }

        /// <summary>Every frame. Server: publish the amount (rounded: only changes are sent). Others: take the meal.</summary>
        private void Update()
        {
            if (!IsSpawned) return;
            if (IsServer)
            {
                float rounded = Mathf.Round(ServerAmount * 10f) / 10f;
                if (!Mathf.Approximately(_netAmount.Value, rounded)) _netAmount.Value = rounded;
                return;
            }
            Meal = _netMeal.Value.TryGet(out NetworkObject meal) ? meal.GetComponent<Organic>() : null;
            Dragging = _netDragging.Value;
        }

        /// <summary>
        /// Every machine: food its tentacles have hold of is dragged toward its knot, by the food's center, so the rest of
        /// it trails behind, but only while nothing of the place is in between (it isn't hauled into a wall). On the server
        /// the claimant feels the same pull back.
        /// </summary>
        private void FixedUpdate()
        {
            if (!IsSpawned) return;
            Vector3 knot = _mass.transform.position;
            Vector3 knotVelocity = (knot - _knotBefore) / Time.fixedDeltaTime;   // the same way on every machine
            _knotBefore = knot;
            if (!Dragging || Meal == null || knotVelocity.magnitude > 80f) return;   // a jump: placed, not moved
            Rigidbody food = Meal.CenterBody;
            if (food == null || food.isKinematic) return;   // nothing to drag right now (Organic reports a missing body)
            if (!_mass.ClearOfPlace(food.position, knot)) return;   // only along a clear line: never into a wall

            Vector3 wanted = (knot - food.position) * DragStiffness + (knotVelocity - food.linearVelocity) * DragDamping;   // m/s²
            Vector3 force = Vector3.ClampMagnitude(wanted * Meal.TotalMass, Profile.eating.foodDragForce);   // N
            food.AddForce(force, ForceMode.Force);
            if (IsServer && _mass.Body != null && !_mass.Body.isKinematic) _mass.Body.AddForce(-force, ForceMode.Force);
        }
    }
}
