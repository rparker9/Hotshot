namespace Hotshot.Claimants
{
    /// <summary>
    /// The appetite loop's other half: biomass in (eating, ServerAddBiomass) makes it bigger, biomass out (a tentacle
    /// shot off takes its share) makes it smaller and hungrier. Server only, like the mind.
    ///
    ///   - Size, reach and the rest follow biomass on their own (ClaimantMass.Growth.cs); this keeps its health in step.
    ///   - It grows a tentacle back, one at a time, every Tentacle Regrow Time, while it has fewer than its biomass should have:
    ///     so a bigger one grows new ones, and one that's been shot up grows back as many as it can still afford.
    /// </summary>
    public sealed class ClaimantGrowth
    {
        private readonly ClaimantMind _me;
        private float _sinceGrew;   // s

        public ClaimantGrowth(ClaimantMind me) => _me = me;

        private ClaimantProfile Profile => _me.Profile;

        /// <summary>How many tentacles its biomass should have.</summary>
        public int Target => Profile.growth.Tentacles(_me.Motor.Biomass, Profile.body.tentacleCount);

        public void Tick(float dt)
        {
            _me.Wounds.SetMaxHealth(Profile.growth.healthPerBiomass * _me.Motor.Biomass);

            _sinceGrew += dt;
            if (_sinceGrew < Profile.growth.tentacleRegrowTime || _me.Wounds.ArmsLeft >= Target) return;
            for (int i = 0; i < _me.Hands.Arms; i++)
            {
                if (_me.Motor.Jobs[i].Kind != JobKind.Severed) continue;
                _me.Hands.Regrow(i);
                _me.Wounds.Regrown(i);
                _sinceGrew = 0f;
                return;
            }
        }

        /// <summary>A tentacle was shot off: it takes its share of the biomass with it, and it's hungrier for it.</summary>
        public void Lost(int arm)
        {
            float share = _me.Motor.Biomass / UnityEngine.Mathf.Max(1, Target) * Profile.growth.biomassLostPerSeveredTentacle;
            _me.Motor.ServerAddBiomass(-share);
            _me.Feelings.Fed(-share / Profile.eating.biomassForFullMeal);
            _sinceGrew = 0f;   // it takes a while to start growing a new one
        }
    }
}
