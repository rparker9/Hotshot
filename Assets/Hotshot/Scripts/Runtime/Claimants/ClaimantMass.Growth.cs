using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Growth: its size follows its biomass (ClaimantMotor.Biomass, synced), worked out the same on every machine.
    /// The knot, the tentacles' length and thickness, the hitboxes and (on the server) its mass all scale with it.
    ///
    /// Each tentacle is there or not by its job: Severed means not there (never grown, or cut off). One that's there
    /// grows out of the knot over Tentacle Regrow Time; the mind decides when one grows back (ClaimantGrowth).
    /// </summary>
    public sealed partial class ClaimantMass
    {
        private float[] _grown = new float[0];   // per tentacle: 0 = not there .. 1 = fully grown (every machine)

        /// <summary>How big it is next to its Build size, from its biomass.</summary>
        public float Scale { get; private set; } = 1f;

        /// <summary>
        /// Where tentacle i sits among the 16 places on the knot: bit-reversed, so however many it has grown (always the
        /// first few), they're spread all round it instead of bunched on top.
        /// </summary>
        private static int Spread(int i)
        {
            int r = 0;
            for (int b = 0; b < 4; b++)
                if ((i & (1 << b)) != 0) r |= 1 << (3 - b);
            return r;
        }

        /// <summary>When it's built: the tentacles it starts with are fully grown; the rest were never there.</summary>
        private void BuildGrowth()
        {
            _grown = new float[count];
            int grown = _motor.Profile.growth.Tentacles(_motor.Biomass, Shape.tentacleCount);
            for (int i = 0; i < count; i++)
            {
                bool there = i < grown;
                _grown[i] = there ? 1f : 0f;
                _severed[i] = !there;   // never there: nothing to drop when Looks sees it's Severed
                _tentacles[i].Show(there);
            }
            Resize(0f);
        }

        /// <summary>Every frame, every machine: its size from its biomass, and each tentacle growing or gone.</summary>
        private void Resize(float dt)
        {
            ClaimantProfile.Growth growth = _motor.Profile.growth;
            Scale = growth.Scale(_motor.Biomass);
            float radius = Radius;

            if (_shape != null && !Mathf.Approximately(_shape.radius, radius)) _shape.radius = radius;
            if (_rb != null && IsServer) _rb.mass = mass * Scale * Scale * Scale;
            if (_hitbox != null) _hitbox.Radius = radius * 1.3f;
            for (int i = 0; i < _lumps.Length; i++) _lumps[i].localScale = Vector3.one * (Lumps[i].w * radius * 2f);

            float step = dt / growth.tentacleRegrowTime;
            for (int i = 0; i < _tentacles.Length; i++)
            {
                if (JobOf(i) == JobKind.Severed) continue;   // gone: left as it was, so the piece that drops is the right size (Looks)
                float grown = _grown[i] = Mathf.Min(1f, _grown[i] + step);
                ClaimantTentacle tentacle = _tentacles[i];
                tentacle.Length = tentacle.BaseLength * Scale * Mathf.Max(grown, 0.05f);
                tentacle.Width = tentacle.BaseWidth * Scale * Mathf.Lerp(0.3f, 1f, grown);
                if (i >= _parts.GetLength(0)) continue;
                for (int p = 0; p < PartRadii.Length; p++) _parts[i, p].Radius = PartRadii[p] * Scale;
            }
        }

        /// <summary>How grown this tentacle is: 0 = not there, 1 = fully grown.</summary>
        public float GrownOf(int tentacle) => tentacle < _grown.Length ? _grown[tentacle] : 0f;
    }
}
