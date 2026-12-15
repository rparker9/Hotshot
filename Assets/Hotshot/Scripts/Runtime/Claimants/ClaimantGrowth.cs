namespace Hotshot.Claimants
{
    /// <summary>
    /// The appetite loop's other half: biomass in (eating, ClaimantBiomass.ServerAdd) makes it bigger, biomass out (a tentacle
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
        public int Target => Profile.growth.Tentacles(_me.Biomass.Amount, Profile.body.tentacleCount);

        public void Tick(float dt)
        {
            _me.Wounds.SetMaxHealth(Profile.growth.healthPerBiomass * _me.Biomass.Amount);

            _sinceGrew += dt;
            if (_sinceGrew < Profile.growth.tentacleRegrowTime || _me.Wounds.TentaclesLeft >= Target) return;
            for (int i = 0; i < _me.Tentacles.Slots; i++)
            {
                if (_me.Motor.Jobs[i].Kind != JobKind.Severed) continue;
                _me.Tentacles.Regrow(i);
                _me.Wounds.Regrown(i);
                _sinceGrew = 0f;
                return;
            }
        }

        /// <summary>A tentacle was shot off: it takes its share of the biomass with it, and it's hungrier for it.</summary>
        public void Lost(int tentacle)
        {
            float share = _me.Biomass.Amount / UnityEngine.Mathf.Max(1, Target) * Profile.growth.biomassLostPerSeveredTentacle;
            _me.Biomass.ServerAdd(-share);
            _me.Feelings.Fed(-share / Profile.eating.biomassForFullMeal);
            _sinceGrew = 0f;   // it takes a while to start growing a new one
        }
    }
}
