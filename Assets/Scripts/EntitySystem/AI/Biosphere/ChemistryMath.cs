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
            => React(inCell ? view.Intracellular : view.Environmental, (float*)amounts.GetUnsafePtr(), offset, dt, minExtent);

        public static float4 ElementMass(in ChemistryView view, NativeArray<float> amounts, int offset)
            => ElementMass(in view, (float*)amounts.GetUnsafeReadOnlyPtr(), offset);

        public static float Extent(in ReactionDef def, float* amounts, int offset, float rateDt)
        {
            float limit = float.MaxValue;
            for (int t = 0; t < def.Reactants; t++)
            {
                int count = def.ReactantCount[t];
                limit = math.min(limit, amounts[offset + def.ReactantSubstance[t]] / count);
            }
            return limit == float.MaxValue ? 0f : math.max(limit, 0f) * math.saturate(rateDt);
        }

        public static float React(NativeArray<ReactionDef> reactions, float* amounts, int offset, float dt, float minExtent)
        {
            float energy = 0f;
            for (int r = 0; r < reactions.Length; r++)
            {
                ReactionDef def = reactions[r];
                float extent = Extent(in def, amounts, offset, def.Rate * dt);
                if (!(extent > minExtent)) continue;

                for (int t = 0; t < def.Terms; t++)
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
