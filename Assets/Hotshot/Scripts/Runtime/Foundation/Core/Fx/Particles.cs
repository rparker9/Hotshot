using UnityEngine;

namespace Hotshot.Core
{
    public static class Particles
    {
        /// <summary>Switches a looping effect on or off; what's already out fades by itself. Fine every frame, and with none (null).</summary>
        public static void Run(ParticleSystem system, bool on)
        {
            if (system == null || system.isEmitting == on) return;
            if (on) system.Play();
            else system.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }
    }
}
