using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Biosphere
{
    public static unsafe class ChemistryMath
    {
        public static float Extent(in ReactionDef def, NativeArray<float> amounts, int offset, float rateDt)
            => Extent(in def, (float*)amounts.GetUnsafeReadOnlyPtr(), offset, rateDt);

        public static float React(in ChemistryView view, NativeArray<float> amounts, int offset, float dt, bool inCell, float minExtent)
            => React(in view, (float*)amounts.GetUnsafePtr(), offset, dt, inCell, minExtent);

        public static float4 ElementMass(in ChemistryView view, NativeArray<float> amounts, int offset)
            => ElementMass(in view, (float*)amounts.GetUnsafeReadOnlyPtr(), offset);

        public static float Extent(in ReactionDef def, float* amounts, int offset, float rateDt)
        {
            float limit = float.MaxValue;
            for (int t = 0; t < ChemistryTable.MaxTerms; t++)
            {
                int count = def.ReactantCount[t];
                if (count <= 0) continue;
                limit = math.min(limit, amounts[offset + def.ReactantSubstance[t]] / count);
            }
            return limit == float.MaxValue ? 0f : math.max(limit, 0f) * math.saturate(rateDt);
        }

        public static float React(in ChemistryView view, float* amounts, int offset, float dt, bool inCell, float minExtent)
        {
            float energy = 0f;
            for (int r = 0; r < view.Reactions.Length; r++)
            {
                ReactionDef def = view.Reactions[r];
                float rate = inCell ? def.CellRate : def.Rate;
                if (!(rate > 0f)) continue;

                float extent = Extent(in def, amounts, offset, rate * dt);
                if (!(extent > minExtent)) continue;

                for (int t = 0; t < ChemistryTable.MaxTerms; t++)
                {
                    int rc = def.ReactantCount[t];
                    if (rc > 0)
                    {
                        int at = offset + def.ReactantSubstance[t];
                        amounts[at] = math.max(amounts[at] - rc * extent, 0f);
                    }
                    int pc = def.ProductCount[t];
                    if (pc > 0) amounts[offset + def.ProductSubstance[t]] += pc * extent;
                }
                energy += extent * def.EnergyYield;
            }
            return energy;
        }

        public static float4 ElementMass(in ChemistryView view, float* amounts, int offset)
        {
            float4 mass = float4.zero;
            for (int s = 0; s < view.Substances; s++) mass += (float4)view.Composition[s] * amounts[offset + s];
            return mass;
        }
    }
}
