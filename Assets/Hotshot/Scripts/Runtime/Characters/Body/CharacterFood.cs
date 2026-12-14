using UnityEngine;
using Hotshot.World;

namespace Hotshot.Characters
{
    /// <summary>
    /// Makes a character edible: put it beside an Organic on the character (NPC_Dummy; not the Player, for now).
    /// It connects the claimants' eating to the character's ragdoll and nothing more:
    ///   - a claimant goes for the Hips (on every machine, standing or down);
    ///   - grabbed, it's pulled over toward the claimant (a server knockdown) and kept down while it's held;
    ///   - down, it's dragged by its physics pelvis, on the server; the others see the ragdoll's pose stream.
    /// Eaten to nothing, the Organic despawns it.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterRagdoll))]
    public sealed class CharacterFood : MonoBehaviour, IFoodBody
    {
        [Tooltip("How hard being grabbed pulls it over toward the claimant (m/s).")]
        [SerializeField, Min(0f)] private float pullOver = 3f;
        [Tooltip("How long it stays pinned down after the last moment it was held. Then it can get up again.")]
        [SerializeField, Min(0.1f)] private float pinTime = 0.6f;

        private CharacterRagdoll _ragdoll;

        private void Awake()
        {
            _ragdoll = GetComponent<CharacterRagdoll>();
            if (GetComponent<Organic>() == null)
                Debug.LogError($"[CharacterFood] {name}: no Organic beside it, so nothing will try to eat it.", this);
        }

        public Transform Center => _ragdoll.Pelvis != null ? _ragdoll.Pelvis : transform;
        public Rigidbody DragBody => _ragdoll.ServerDownPelvis;
        public float Mass => _ragdoll.PhysicsMass;

        public void ServerHeld(Vector3 by)
        {
            if (!_ragdoll.IsSpawned) return;   // despawning (eaten): nothing left to hold

            _ragdoll.ServerPinDown(pinTime);
            if (_ragdoll.IsDown) return;

            // Legs swept toward it: it falls toward what's got it.
            Vector3 toward = by - transform.position;
            toward.y = 0f;
            Vector3 pull = (toward.sqrMagnitude > 1e-4f ? toward.normalized : transform.forward) * pullOver;
            _ragdoll.ServerKnockDown(pull + Vector3.up, transform.position + Vector3.up * 0.3f, pull);
        }
    }
}
