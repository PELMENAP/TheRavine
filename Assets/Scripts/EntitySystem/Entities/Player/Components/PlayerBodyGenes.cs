using Unity.Mathematics;

using TheRavine.Base;

namespace TheRavine.EntityControl
{
    public static class PlayerBodyGenes
    {
        // A body made from nothing is born as a colony founder is: the building genes of one drawn template, the rest random.
        public static GeneticParameters NewBody()
        {
            var genes = GeneticParameters.Default;
            SimulationRules.Active.DrawFounderBuilding()?.WriteFounder(ref genes);
            return genes.GetMutatedGeneticParameters();
        }

        public static float[] Capture(in GeneticParameters genes)
            => GeneticParameters.AsReadOnlySpan(in genes).ToArray();

        public static bool TryRestore(float[] values, out GeneticParameters genes)
        {
            genes = default;
            if (values == null || values.Length != GeneticParameters.GeneCount || values.Length > PlayerProfileStore.MaxGenes) return false;
            for (int i = 0; i < values.Length; i++)
            {
                var (min, max, _) = GeneticParameters.ParameterRanges[i];
                float margin = max - min;
                if (!math.isfinite(values[i]) || values[i] < min - margin || values[i] > max + margin) return false;
            }
            var span = GeneticParameters.AsSpan(ref genes);
            for (int i = 0; i < span.Length; i++) span[i] = values[i];
            return true;
        }

        public static PlayerBodySave ToSave(PlayerBody body)
        {
            if (body == null) return null;
            return new PlayerBodySave
            {
                Genes = Capture(in body.GenesRef),
                Age = body.TimeAlive,
                MateLoci = body.MateLoci,
                BodyId = body.EntityId,
                ParentId = body.ParentId,
                MateId = body.MateId,
                ColonyId = body.Colony != null ? body.Colony.ColonyId : 0,
            };
        }
    }
}
