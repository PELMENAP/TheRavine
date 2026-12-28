using Unity.Mathematics;

namespace TheRavine.EntitySystem.AI.Perception
{
    public sealed partial class SpatialMemory
    {
        private int _survey;
        private float _surveyAt;
        public bool HasFrontier { get; private set; }
        public float2 Frontier { get; private set; }

        private int OpenSides(int2 key)
        {
            int open = 0;
            for (int d = 0; d < 8; d++)
            {
                int2 next = key + Offset(d);
                if ((!Find(next, out int i) || Confidence(i) < SimulationRules.Frame.SpatialUnfamiliar)
                    && Block(key, next) < SimulationRules.Frame.SpatialMinConfidence) open++;
            }
            return open;
        }

        // Re-evaluate the incumbent alongside a rotating, bounded sample of personal anchors.
        private void Survey(float2 self)
        {
            ref readonly var r = ref SimulationRules.Frame;
            if (SimulationClock.Time < _surveyAt) return;
            _surveyAt = SimulationClock.Time + r.SpatialFrontierInterval;
            bool retained = HasFrontier;
            HasFrontier = false;
            if (Count <= 8 || OpenSides(Key(self)) > 0) return;
            float best = 0f;
            int limit = math.min(Count, math.max(1, r.SpatialFrontierSamples));
            for (int n = -1; n < limit; n++)
            {
                int i;
                if (n < 0)
                {
                    if (!retained || !Find(Key(Frontier), out i)) continue;
                }
                else
                {
                    i = _survey % Count;
                    _survey = (i + 1) % Count;
                }
                float2 pos = _cells[i].Anchor;
                int2 k = Key(pos);
                if (i == _current || Confidence(i) < r.SpatialUnfamiliar || Rejected(pos)) continue;
                int gain = OpenSides(k);
                if (gain == 0) continue;
                float travel = math.distance(self, pos) / _size * (1f + _needs.Hunger + _needs.Load + _needs.Cold);
                float cost = travel * r.SpatialEnergyCost + (1f - Reliability(i)) * r.SpatialUnknownCost
                    + Risk(i) * r.SpatialRiskCost * _caution * (1f + _needs.Injury + _needs.Stress)
                    + (Recent(k) ? r.SpatialRecentPenalty : 0f);
                float score = gain * _curiosity * r.SpatialNovelty / (1f + math.max(0f, cost));
                if (n < 0) score *= 1f + r.SpatialSwitchMargin;
                if (score <= best) continue;
                best = score;
                Frontier = pos;
                HasFrontier = true;
            }
        }
    }
}
