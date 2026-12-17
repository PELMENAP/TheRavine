using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

public unsafe partial class DelayedPerceptron
{
    private NativeArray<float> _gradMag;
    private float[] _utility;
    private int[]   _age;
    private int     _sinceCheck;

    public int  HiddenNeurons => _layout.HiddenSum - _layout.OutputSize;
    public int  DormantNeurons { get; private set; }
    public long NeuronsRecycled { get; private set; }
    public bool PlasticityMeasured { get; private set; }

    private float* GradientMagnitudes(int neurons)
    {
        if (!_gradMag.IsCreated)
            _gradMag = new NativeArray<float>(neurons, Allocator.Persistent, NativeArrayOptions.ClearMemory);
        return (float*)_gradMag.GetUnsafePtr();
    }

    internal void StepPlasticity(in PlasticitySettings s)
    {
        if (!_gradMag.IsCreated) return;
        StepPlasticity(new ReadOnlySpan<float>(_gradMag.GetUnsafeReadOnlyPtr(), _gradMag.Length), in s);
    }

    public void StepPlasticity(ReadOnlySpan<float> gradientMagnitude, in PlasticitySettings s)
    {
        int hidden = HiddenNeurons;
        if (hidden <= 0 || gradientMagnitude.Length < hidden) return;
        if (_utility == null)
        {
            _utility = new float[hidden];
            _age     = new int[hidden];
        }

        float decay = Math.Clamp(s.UtilityDecay, 0f, 1f);
        for (int i = 0; i < hidden; i++)
        {
            float g = gradientMagnitude[i];
            if (!float.IsFinite(g)) g = 0f;
            _utility[i] = _age[i] == 0 ? g : decay * _utility[i] + (1f - decay) * g;
            if (_age[i] < int.MaxValue) _age[i]++;
        }

        if (++_sinceCheck < Math.Max(s.CheckInterval, 1)) return;
        _sinceCheck = 0;
        CheckDormant(in s);
    }

    private void CheckDormant(in PlasticitySettings s)
    {
        int L = _layout.L;
        int widest = 0;
        for (int l = 0; l < L - 1; l++) widest = Math.Max(widest, _layout.LayerSizes[l + 1]);
        Span<int> picked = stackalloc int[Math.Max(widest, 1)];

        int dormantTotal = 0;
        int recycled     = 0;
        for (int l = 0; l < L - 1; l++)
        {
            int neurons = _layout.LayerSizes[l + 1];
            int start   = _layout.DeltaOffset[l];
            int limit   = s.Recycle ? Math.Min(neurons, (int)MathF.Ceiling(Math.Max(s.RecycleShare, 0f) * neurons)) : 0;

            int taken = NeuronRecycler.SelectDormant(_utility.AsSpan(start, neurons), _age.AsSpan(start, neurons),
                s.DormantRatio, s.Maturity, picked.Slice(0, limit), out int dormant);
            dormantTotal += dormant;
            if (taken == 0) continue;

            if (recycled == 0) BeginWeightEdit();
            Span<float> w = EditedWeights;
            Span<float> b = EditedBiases;
            for (int k = 0; k < taken; k++)
            {
                int n = picked[k];
                NeuronRecycler.Recycle(w, b, _layout, l, n, s.BiasRange);
                _age[start + n] = 0;
            }
            recycled += taken;
        }

        DormantNeurons     = dormantTotal;
        PlasticityMeasured = true;
        if (recycled == 0) return;

        NeuronsRecycled += recycled;
        WeightVersion++;
    }

    private void BeginWeightEdit()
    {
        if (_wN.IsCreated)
        {
            EnsureNative();
            _managedStale = true;
        }
        else _nativeStale = true;
    }

    private Span<float> EditedWeights => _wN.IsCreated ? new Span<float>(_wN.GetUnsafePtr(), _wN.Length) : _wt;
    private Span<float> EditedBiases  => _bN.IsCreated ? new Span<float>(_bN.GetUnsafePtr(), _bN.Length) : _bt;
}
