using System;

public struct PlasticitySettings
{
    public bool  Track;
    public bool  Recycle;
    public float UtilityDecay;
    public float DormantRatio;
    public int   Maturity;
    public int   CheckInterval;
    public float RecycleShare;
    public float BiasRange;

    public static PlasticitySettings From(SimulationRules r, bool track, bool recycle) => new PlasticitySettings
    {
        Track         = track || recycle,
        Recycle       = recycle,
        UtilityDecay  = r.PlasticityUtilityDecay,
        DormantRatio  = r.PlasticityDormantRatio,
        Maturity      = r.PlasticityMaturity,
        CheckInterval = r.PlasticityCheckInterval,
        RecycleShare  = r.PlasticityRecycleShare,
        BiasRange     = r.InitBiasRange,
    };
}

public static class NeuronRecycler
{
    public static void InitIncoming(Span<float> w, Span<float> b, PerceptronLayout lay, int l, int n, float biasRange)
    {
        int inputs  = lay.LayerSizes[l];
        int neurons = lay.LayerSizes[l + 1];

        float wScale   = MathF.Sqrt(2f / (neurons + inputs));
        float tauScale = 0.1f / MathF.Sqrt(inputs);

        int wi = lay.RowIndex(l, n);
        for (int i = 0; i < inputs; i++)
        {
            w[wi + (i << 1)]     = DelayedPerceptron.SampleGaussian() * wScale;
            w[wi + (i << 1) + 1] = RavineRandom.RangeFloat(-tauScale, tauScale);
        }

        int bi = lay.BiasIndex(l, n);
        b[bi]     = RavineRandom.RangeFloat(-biasRange, biasRange);
        b[bi | 1] = 0f;
    }

    public static void SilenceOutgoing(Span<float> w, PerceptronLayout lay, int l, int n)
    {
        int next = l + 1;
        int col  = n << 1;
        int rows = lay.LayerSizes[next + 1];
        for (int m = 0; m < rows; m++)
        {
            int row = lay.RowIndex(next, m);
            w[row + col]     = 0f;
            w[row + col + 1] = 0f;
        }
    }

    public static void Recycle(Span<float> w, Span<float> b, PerceptronLayout lay, int l, int n, float biasRange)
    {
        if (l < 0 || l >= lay.L - 1) return;
        InitIncoming(w, b, lay, l, n, biasRange);
        SilenceOutgoing(w, lay, l, n);
    }

    public static int SelectDormant(ReadOnlySpan<float> utility, ReadOnlySpan<int> age, float ratio, int maturity,
        Span<int> picked, out int dormant)
    {
        dormant = 0;
        int count = utility.Length;
        if (count == 0) return 0;

        float sum = 0f;
        for (int i = 0; i < count; i++) sum += utility[i];
        if (!(sum > 0f)) return 0;

        float limit = ratio * sum / count;
        int taken = 0;
        for (int i = 0; i < count; i++)
        {
            float u = utility[i];
            if (!(u <= limit)) continue;
            dormant++;
            if (age[i] < maturity || picked.Length == 0) continue;

            if (taken == picked.Length)
            {
                if (!(u < utility[picked[taken - 1]])) continue;
                taken--;
            }

            int pos = taken++;
            while (pos > 0 && utility[picked[pos - 1]] > u)
            {
                picked[pos] = picked[pos - 1];
                pos--;
            }
            picked[pos] = i;
        }
        return taken;
    }
}
