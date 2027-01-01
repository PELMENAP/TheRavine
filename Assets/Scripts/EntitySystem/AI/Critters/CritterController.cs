using Unity.Collections;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Critters
{
    public static class CritterController
    {
        public static void Run(NativeArray<float> genes, int geneOffset, NativeArray<float> sense, int senseOffset,
            NativeArray<float> output, int outputOffset)
        {
            for (int o = 0; o < CritterOutput.Count; o++)
            {
                int row = geneOffset + CritterGenome.WeightIndex(o, 0);
                float sum = genes[geneOffset + CritterGenome.BiasIndex(o)];
                for (int s = 0; s < CritterSense.Count; s++) sum += genes[row + s] * sense[senseOffset + s];
                output[outputOffset + o] = math.tanh(sum);
            }
        }
    }
}
