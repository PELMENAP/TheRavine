using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Biosphere
{
    [BurstCompile(FloatMode = FloatMode.Fast)]
    public struct ChemistryReactionJob : IJob
    {
        public ChemistryView Chem;
        public NativeArray<float> Amounts;
        public int   Cells;
        public float Dt;
        public float MinExtent;

        public void Execute()
        {
            int channels = Chem.Channels;
            for (int c = 0; c < Cells; c++)
                ChemistryMath.React(in Chem, Amounts, c * channels, Dt, false, MinExtent);
        }
    }

    [BurstCompile(FloatMode = FloatMode.Fast)]
    public struct ChemistryDiffusionJob : IJob
    {
        public ChemistryView Chem;
        [ReadOnly] public NativeArray<float> Read;
        [WriteOnly] public NativeArray<float> Write;
        public int   Side;
        public float Dt;

        public void Execute()
        {
            int channels = Chem.Channels;
            for (int z = 0; z < Side; z++)
            for (int x = 0; x < Side; x++)
            {
                int c = z * Side + x;
                for (int ch = 0; ch < channels; ch++)
                {
                    float k = math.min(0.25f, Chem.Diffusion[ch] * Dt);
                    int   i = c * channels + ch;
                    float v = Read[i];
                    float acc = 0f;
                    if (x > 0)        acc += Read[i - channels] - v;
                    if (x < Side - 1) acc += Read[i + channels] - v;
                    if (z > 0)        acc += Read[i - Side * channels] - v;
                    if (z < Side - 1) acc += Read[i + Side * channels] - v;
                    Write[i] = v + k * acc;
                }
            }
        }
    }

    [BurstCompile(FloatMode = FloatMode.Fast)]
    public struct ChemistryExchangeJob : IJob
    {
        public ChemistryView Chem;
        public NativeArray<float> Amounts;
        public int   Cells;
        public float Dt;

        public void Execute()
        {
            int channels = Chem.Channels;
            int substances = Chem.Substances;
            for (int c = 0; c < Cells; c++)
            {
                int o = c * channels;
                for (int s = 0; s < substances; s++)
                    Amounts[o + s] += (Chem.Reference[s] - Amounts[o + s]) * math.saturate(Chem.Exchange[s] * Dt);
                for (int m = 0; m < Chem.Morphogens; m++)
                    Amounts[o + substances + m] *= math.exp(-Chem.Decay[m] * Dt);
            }
        }
    }
}
