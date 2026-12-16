using UnityEngine;
using Hotshot.Audio;

namespace Hotshot.Combat
{
    /// <summary>
    /// What a hit on one kind of surface looks and sounds like: flesh, a claimant's body, later metal or wood.
    /// Bodies hand theirs out through IHitReactor.HitFx; anything else gets the weapon's own impact.
    /// </summary>
    [CreateAssetMenu(menuName = "Hotshot/Surface Fx")]
    public sealed class SurfaceFx : ScriptableObject
    {
        [Tooltip("Spawned at the hit, facing out of the surface, gone after 3 s.")]
        public GameObject impactPrefab;
        [Tooltip("Played at the hit.")]
        public SoundDef impactSound;

        private void OnValidate()
        {
            if (impactPrefab == null) Debug.LogWarning($"[SurfaceFx] {name}: no Impact Prefab, so hits show nothing.", this);
            if (impactSound == null) Debug.LogWarning($"[SurfaceFx] {name}: no Impact Sound, so hits are silent.", this);
        }
    }
}
