using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// Particle systems for fields' looks, made in code: they show only what Emit gives them (no emission of their own),
    /// in world space, fading in and out over each particle's life.
    /// </summary>
    public static class FieldParticles
    {
        /// <summary>A particle system under this parent, drawn with this material.</summary>
        public static ParticleSystem Make(Transform parent, string label, Material material, float gravity)
        {
            var holder = new GameObject(label);
            holder.transform.SetParent(parent, false);
            var particles = holder.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = particles.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 2000;
            main.gravityModifier = gravity;
            ParticleSystem.EmissionModule emission = particles.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = particles.shape;
            shape.enabled = false;

            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                         new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(1f, 0.5f), new GradientAlphaKey(0f, 1f) });
            ParticleSystem.ColorOverLifetimeModule color = particles.colorOverLifetime;
            color.enabled = true;
            color.color = fade;

            var drawn = holder.GetComponent<ParticleSystemRenderer>();
            drawn.sharedMaterial = material;
            drawn.maxParticleSize = 2f;   // of the screen: one close up isn't shrunk
            drawn.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            drawn.receiveShadows = false;
            particles.Play();
            return particles;
        }

        /// <summary>One particle.</summary>
        public static void Emit(ParticleSystem particles, Vector3 at, Vector3 velocity, float time, float size) =>
            particles.Emit(new ParticleSystem.EmitParams
            {
                position = at,
                velocity = velocity,
                startLifetime = time,
                startSize = size,
                startColor = Color.white,
            }, 1);
    }
}
