using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// The rules every body's Elements share: how long things last, how far electricity jumps, and the effects they show.
    /// One asset (Data/World/Elements), on every Elements.
    /// </summary>
    [CreateAssetMenu(menuName = "Hotshot/World/Element Settings")]
    public sealed class ElementSettings : ScriptableObject
    {
        [Header("Wet")]
        [Tooltip("How long something stays wet once it's out of the water. Higher = conducts for longer.")]
        [Unit("s")][Min(0.5f)] public float wetTime = 10f;

        [Header("Electricity")]
        [Tooltip("How long a full charge stuns. Higher = helpless for longer.")]
        [Unit("s")][Min(0.1f)] public float shockTime = 1.5f;
        [Tooltip("After a stun, how long it can't be charged again. Higher = more of a chance to fight back.")]
        [Unit("s")][Min(0f)] public float shockRest = 3f;
        [Tooltip("How much charge drains away each second. Higher = it takes a faster gun to stun.")]
        [Min(0f)] public float chargeDrain = 20f;
        [Tooltip("How far an arc jumps to something ordinary. Higher = longer chains.")]
        [Unit("m")][Min(0.1f)] public float arcReach = 5f;
        [Tooltip("How far an arc jumps to something metal or wet. It also prefers them: against Arc Reach, they count as that much nearer.")]
        [Unit("m")][Min(0.1f)] public float conductorReach = 10f;

        [Header("Looks")]
        [Tooltip("The lightning between two bodies, and the small ones crawling over something shocked.")]
        public ArcBolt arc;
        [Tooltip("Played where an arc lands.")]
        public GameObject zap;
        [Tooltip("The drops falling off something wet (Hotshot/Puff).")]
        public Material dripMaterial;
        [Tooltip("Drops a second while soaked; fewer as it dries.")]
        [Min(0f)] public float dripsPerSecond = 14f;
        [Tooltip("How shiny wet things are: the Smoothness of materials that have one.")]
        [Range(0f, 1f)] public float wetSmoothness = 0.9f;
        [Tooltip("Small arcs a second crawling over something shocked.")]
        [Min(0f)] public float crawlsPerSecond = 14f;

        private void OnValidate()
        {
            if (arc == null) Debug.LogWarning($"[ElementSettings] {name}: no Arc, so lightning is invisible. Assign Prefabs/FX_Arc.", this);
            if (zap == null) Debug.LogWarning($"[ElementSettings] {name}: no Zap, so nothing shows where lightning lands. Assign Prefabs/Weapons/FX_Impact Hornet.", this);
            if (dripMaterial == null) Debug.LogWarning($"[ElementSettings] {name}: no Drip Material, so wet things don't drip. Assign Materials/Water Drip.", this);
        }
    }
}
