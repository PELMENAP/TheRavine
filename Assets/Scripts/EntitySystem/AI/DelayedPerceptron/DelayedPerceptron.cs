using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;

public unsafe partial class DelayedPerceptron : IDisposable
{
    private float[] _wt;
    private float[] _bt;
    private bool[]  _residual;

    private PerceptronLayout _layout;
    private PerceptronLayout _ctxLayout;

    public const float DurationNoiseSigma = 0.5f;
    public const float AuxNoiseSigma      = 0.6f;
    public const float TauEpsilon = 1e-4f;

    public int[] LayerSizes { get; private set; }
    public PerceptronLayout Layout => _layout;
    public int WeightVersion { get; private set; }
    public long TotalTrainingSteps { get; private set; }

    public float OptimizerMaxGradNorm = 3f;

    private const float BaseLearningRateReference    = 0.0525f;
    private const float InvBaseLearningRateReference = 1f / BaseLearningRateReference;

    private const int DefaultTruncWindow      = 8;
    private const int DefaultDecisionCapacity = 16;

    private NativeArray<float> _wN;
    private NativeArray<float> _bN;
    private bool _nativeStale = true;
    private bool _managedStale;

    private NativeArray<KernelLayout> _kernel;
    private bool  _hasColonyLearning;
    private float _colonyLr;
    private float _colonyGradNorm;
    private float _colonyEntropyReg;
    private bool  _ltcBounded;
    private float _tauMin = TauEpsilon;
    private float _tauMax = float.MaxValue;

    private NativeList<TrainTicket>  _tickets;
    private NativeArray<TrainResult> _results;
    private PerceptronContext[]      _ticketOwners = Array.Empty<PerceptronContext>();

    private NativeArray<float> _accum;
    private NativeArray<float> _scratch;
    private NativeArray<float> _work;
    private NativeArray<byte>  _accumTouched;
    private NativeArray<byte>  _scratchTouched;
    private NativeArray<int>   _contrib;
    private NativeArray<int>   _applyNonFinite;
    private int                _pendingApplyNeurons;
    private NativeArray<float> _groupAccum;
    private NativeArray<byte>  _groupTouched;
    private NativeArray<int>   _groupContrib;
    private int _threads;

    public DelayedPerceptron(int inputSize, int h1, int h2, int h3, int outputSize)
        : this(new[] { inputSize, h1, h2, h3, outputSize }) { }

    public DelayedPerceptron(int[] layerSizes)
    {
        LayerSizes = layerSizes;
        _layout    = new PerceptronLayout(layerSizes, DefaultTruncWindow, DefaultDecisionCapacity, 0);
        InitWeightsAndBiases(SimulationRules.Active.InitBiasRange);
        BuildResidualMask();
    }

    public DelayedPerceptron(DelayedPerceptron parent)
    {
        LayerSizes = parent.LayerSizes;
        _layout    = parent._layout;
        CloneWeights(parent);
        BuildResidualMask();
    }

    private void BuildResidualMask()
    {
        int L = _layout.L;
        _residual = new bool[L];
        for (int l = 1; l < L - 1; l++)
            _residual[l] = LayerSizes[l] == LayerSizes[l + 1];
    }

    public bool HasResidual(int layer) => _residual[layer];

    public PerceptronLayout BuildContextLayout(int truncWindow, int decisionCapacity, int auxOutputs, int decodeOutputs = 0)
    {
        _ctxLayout = new PerceptronLayout(LayerSizes, truncWindow, decisionCapacity, auxOutputs, decodeOutputs);
        if (_kernel.IsCreated) _kernel.Dispose();
        return _ctxLayout;
    }

    public PerceptronContext CreateContext(GeneticParameters? p = null,
        int truncWindow = 8, int decisionCapacity = 16, int auxOutputs = 0)
        => new PerceptronContext(new PerceptronLayout(LayerSizes, truncWindow, decisionCapacity, auxOutputs),
                                 p ?? GeneticParameters.Default);

    public static float DurationFromLogit(float logit, float minDuration, float maxDuration)
    {
        float s = 1f / (1f + MathF.Exp(-logit));
        return minDuration + s * (maxDuration - minDuration);
    }

    internal KernelLayout* KernelPtr
    {
        get
        {
            if (!_kernel.IsCreated)
            {
                _kernel = new NativeArray<KernelLayout>(1, Allocator.Persistent);
                _kernel[0] = KernelLayout.Build(_ctxLayout ?? _layout, _residual);
                ApplyLtc(ref *(KernelLayout*)_kernel.GetUnsafePtr());
            }
            return (KernelLayout*)_kernel.GetUnsafePtr();
        }
    }

    private void ApplyLtc(ref KernelLayout k)
    {
        k.LtcBounded = _ltcBounded ? 1 : 0;
        k.TauMin     = _tauMin;
        k.TauMax     = _tauMax;
    }

    internal void SetLearningGenes(in ColonyGenome genome)
    {
        _hasColonyLearning = true;
        _colonyLr          = genome.BaseLearningRate;
        _colonyGradNorm    = genome.MaxGradientNorm;
        _colonyEntropyReg  = genome.EntropyRegularization;
    }

    internal void SetLtc(LtcMode mode, float tauMin, float tauMax)
    {
        _ltcBounded = mode == LtcMode.Bounded;
        _tauMin     = tauMin;
        _tauMax     = tauMax;
        if (_kernel.IsCreated) ApplyLtc(ref *(KernelLayout*)_kernel.GetUnsafePtr());
    }

    internal void EnsureNative()
    {
        if (!_wN.IsCreated)
        {
            _wN = new NativeArray<float>(_wt.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _bN = new NativeArray<float>(_bt.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _nativeStale = true;
        }
        if (!_nativeStale) return;

        _wN.CopyFrom(_wt);
        _bN.CopyFrom(_bt);
        _nativeStale  = false;
        _managedStale = false;
    }

    internal float* WeightsPtr => (float*)_wN.GetUnsafePtr();
    internal float* BiasesPtr  => (float*)_bN.GetUnsafePtr();

    private void SyncManaged()
    {
        if (!_managedStale || !_wN.IsCreated) return;
        _wN.CopyTo(_wt);
        _bN.CopyTo(_bt);
        _managedStale = false;
    }

    public int BeginForward(PerceptronContext ctx, float dt)
    {
        if (dt > 0f) ctx.DeltaTime = dt;
        return ctx.BpttPtr;
    }

    public DelayedItem FinishDecide(float[] input, PerceptronContext ctx, int slot, ReadOnlySpan<float> bias,
        int delaySteps, ValueCritic critic, float gamma, float simTime,
        float minDuration, float maxDuration, float epsilon, float decay, bool forced, int rareAction = -1, float rareChance = 0f)
    {
        bool biased = !bias.IsEmpty;
        ref readonly var rules = ref SimulationRules.Frame;
        int ordinal = ctx.NextDecisionOrdinal();

        var lay     = ctx.Layout;
        int history = lay.HistoryDepth;

        int stamp = ctx.NextForwardStamp();
        ctx.SlotStamp[slot] = stamp;
        int next = slot + 1;
        ctx.BpttPtr = next == history ? 0 : next;
        if (ctx.BpttCount < history) ctx.BpttCount++;

        var outAct      = ctx.Activation(lay.L);
        int actionCount = lay.ActionCount;

        float entropyBoost = 1f + MathF.Max(0f, rules.ExplorationEntropyTarget - ctx.AverageEntropy);
        float adaptiveEpsilon = MathF.Max(rules.MinEpsilon,
            epsilon * rules.ExplorationEpsilonScale * entropyBoost * decay);
        if (adaptiveEpsilon > 1f) adaptiveEpsilon = 1f;
        if (forced) adaptiveEpsilon = 0f;

        bool isExploration = RavineRandom.RangeFloat() < adaptiveEpsilon;

        var behaviour = biased ? ctx.BiasedProbs : outAct;

        Span<float> explore = stackalloc float[actionCount];
        float invExploreT = 1f / MathF.Max(rules.ExploreTemperature, 1e-3f);
        float exploreSum  = 0f;
        for (int i = 0; i < actionCount; i++)
        {
            float q = MathF.Pow(MathF.Max(behaviour[i], 0f), invExploreT);
            explore[i] = q;
            exploreSum += q;
        }
        if (exploreSum > 1e-12f)
        {
            float inv = 1f / exploreSum;
            for (int i = 0; i < actionCount; i++) explore[i] *= inv;
        }
        else
        {
            for (int i = 0; i < actionCount; i++) explore[i] = 1f / actionCount;
        }

        bool rare = !forced && rareAction >= 0 && rareChance > 0f && RavineRandom.RangeFloat() < rareChance;
        int pred = rare ? rareAction
            : isExploration ? RouletteWheelSelection(explore, actionCount)
            : RouletteWheelSelection(behaviour, actionCount);
        float exploreProbability = explore[pred];
        if (!forced && rareAction >= 0 && rareChance > 0f)
        {
            float regularExplore = (1f - rareChance) * adaptiveEpsilon;
            adaptiveEpsilon = regularExplore + rareChance;
            exploreProbability = (regularExplore * exploreProbability + (pred == rareAction ? rareChance : 0f)) / adaptiveEpsilon;
        }

        float entropy      = CalculateOutputEntropy(outAct, actionCount);
        ctx.AverageEntropy = ctx.AverageEntropy * (1f - ctx.Params.EntropyAlpha)
                           + entropy * ctx.Params.EntropyAlpha;
        ctx.Diagnostics.RecordEntropy(entropy);

        float vNow = critic.Predict(input);

        if (ctx.Decisions.Count >= ctx.Decisions.Capacity)
            FlushOldest(ctx, vNow, critic, gamma, simTime);

        float pBehaviour = forced
            ? 1f
            : (1f - adaptiveEpsilon) * behaviour[pred] + adaptiveEpsilon * exploreProbability;

        var item = ctx.Decisions.Push(ctx.NextDecisionId());
        item.Evaluation         = 0f;
        item.CreatedOrdinal     = ordinal;
        item.Predicted          = pred;
        item.StartTime          = simTime;
        item.Temperature        = ctx.EffectiveTemperature;
        item.ValueEstimate      = vNow;
        item.ExplorationEpsilon = adaptiveEpsilon;
        item.ExploreProb        = exploreProbability;
        item.RareAction         = rare;
        item.ActionForced       = forced;
        item.HasBias            = biased;
        if (biased) bias.Slice(0, actionCount).CopyTo(item.Bias);
        item.LogProbability     = MathF.Log(MathF.Max(pBehaviour, 1e-8f));
        item.BpttSlot           = slot;
        item.BpttStamp          = stamp;
        item.WeightVersion      = WeightVersion;
        Array.Copy(input, item.State, input.Length);
        outAct.Slice(0, actionCount).CopyTo(item.Probs);

        float baseLogit = outAct[lay.DurationIndex];
        float noise     = SampleGaussian() * DurationNoiseSigma;

        item.DurationLogit = baseLogit;
        item.DurationNoise = noise;
        item.Duration      = DurationFromLogit(baseLogit + noise, minDuration, maxDuration);

        int aux = lay.AuxOutputs - lay.DecodeOutputs;
        for (int i = 0; i < lay.DecodeOutputs; i++) item.DecodeOut[i] = outAct[lay.DecodeIndex + i];
        for (int i = 0; i < aux; i++)
        {
            float n = SampleGaussian() * AuxNoiseSigma;
            item.AuxNoise[i] = n;
            item.AuxValue[i] = MathF.Tanh(outAct[lay.HeadingIndex + i] + n);
        }

        if (aux >= 2)
        {
            float s = item.AuxValue[0];
            float c = item.AuxValue[1];

            float len = MathF.Sqrt(s * s + c * c);
            if (len < 1e-4f) { s = 0f; c = 1f; len = 1f; }

            float invLen = 1f / len;
            item.HeadingSin = s * invLen;
            item.HeadingCos = c * invLen;
        }

        ctx.Diagnostics.RecordDecision(item.Duration);

        while (ctx.Decisions.Count > delaySteps)
            FlushOldest(ctx, vNow, critic, gamma, simTime);

        return item;
    }

    public void FlushTerminal(PerceptronContext ctx, ValueCritic critic, float gamma, float penalty, float deathTime,
        int replayCount = 0, int replayPasses = 1, float replayWeight = 1f)
    {
        var ring  = ctx.Decisions;
        int count = ring.Count;
        int replayFrom = count - replayCount;
        float minAdvantage = SimulationRules.Frame.MinTrainAdvantage;

        for (int i = 0; i < count; i++)
        {
            var item = ring[i];
            if (item.Trained) continue;

            bool  last   = i == count - 1;
            float reward = TerminalReward(item.Evaluation, penalty, gamma, deathTime - item.StartTime);

            float tdTarget;
            if (last)
            {
                item.StepsElapsed = 0;
                tdTarget = reward;
            }
            else
            {
                var next = ring[i + 1];
                int n = next.CreatedOrdinal - item.CreatedOrdinal;
                if (n < 1) n = 1;
                item.StepsElapsed = n;
                tdTarget = reward + DiscountTime(gamma, next.StartTime - item.StartTime)
                                  * critic.Predict(next.State, next.DecisionId);
            }

            float advantage = critic.TrainTD(item.State, tdTarget, item.DecisionId);

            ctx.Diagnostics.RecordAdvantage(advantage);
            ctx.Diagnostics.RecordCriticError(advantage);

            item.Trained = true;
            if (MathF.Abs(advantage) <= minAdvantage)
            {
                if (item.DecodeValid) EnqueueTraining(item, 0f, ctx);
                continue;
            }

            if (i < replayFrom)
            {
                EnqueueTraining(item, advantage, ctx);
                continue;
            }

            int passes = Math.Max(replayPasses, 1);
            for (int pass = 0; pass < passes; pass++)
                EnqueueTraining(item, advantage * replayWeight, ctx, pass == 0);
        }

        ring.Clear();
    }

    private void FlushOldest(PerceptronContext ctx, float vNext, ValueCritic critic, float gamma, float simTime)
    {
        var delayed = ctx.Decisions.Oldest;
        if (delayed == null) return;
        ctx.Decisions.PopOldest();
        if (delayed.Trained) return;

        int n = ctx.DecisionOrdinal - delayed.CreatedOrdinal;
        if (n < 1) n = 1;
        delayed.StepsElapsed = n;

        float tdTarget  = delayed.Evaluation + DiscountTime(gamma, simTime - delayed.StartTime) * vNext;
        float advantage = critic.TrainTD(delayed.State, tdTarget, delayed.DecisionId);

        ctx.Diagnostics.RecordAdvantage(advantage);
        ctx.Diagnostics.RecordCriticError(advantage);

        delayed.Trained = true;
        if (MathF.Abs(advantage) > SimulationRules.Frame.MinTrainAdvantage || delayed.DecodeValid)
            EnqueueTraining(delayed, advantage, ctx);
    }

    private void EnqueueTraining(DelayedItem item, float advantage, PerceptronContext ctx, bool decode = true)
    {
        if (!float.IsFinite(advantage))
        {
            ctx.Diagnostics.RecordNonFiniteGradient(1);
            return;
        }

        int steps = ResolveBpttSteps(item, ctx);
        if (steps == 0) return;
        if (advantage > 0f) advantage *= ctx.PositiveAdvantageScale;

        ctx.TrainingSteps++;
        TotalTrainingSteps++;

        if (!_tickets.IsCreated) _tickets = new NativeList<TrainTicket>(Allocator.Persistent);

        var p = ctx.Params;
        var t = new TrainTicket
        {
            Slot                  = item.BpttSlot,
            Steps                 = steps,
            Pred                  = item.Predicted,
            UseStored             = item.WeightVersion == WeightVersion ? 1 : 0,
            Advantage             = advantage,
            Epsilon               = item.ExplorationEpsilon,
            LogProbability        = item.LogProbability,
            DurationNoise         = item.DurationNoise,
            Dt                    = ctx.DeltaTime,
            Temperature           = item.Temperature > 0f ? item.Temperature : p.SoftmaxTemperature,
            EntropyRegularization = _hasColonyLearning ? _colonyEntropyReg : p.EntropyRegularization,
            MaxGradNorm           = _hasColonyLearning ? _colonyGradNorm : p.MaxGradientNorm,
            LrMul                 = (_hasColonyLearning ? _colonyLr : p.BaseLearningRate) * InvBaseLearningRateReference * ctx.LearningScale,
        };

        int ac = ctx.Layout.ActionCount;
        for (int i = 0; i < ac; i++) t.Probs[i] = item.Probs[i];
        int aux = ctx.Layout.AuxOutputs - ctx.Layout.DecodeOutputs;
        for (int i = 0; i < aux; i++) t.AuxNoise[i] = item.AuxNoise[i];

        float decodeWeight = SimulationRules.Frame.SpeechDecodeLossWeight;
        if (decode && item.DecodeValid && decodeWeight > 0f)
        {
            t.DecodeValid  = 1;
            t.DecodeTarget = item.DecodeTarget;
            t.DecodeWeight = decodeWeight;
            for (int i = 0; i < ctx.Layout.DecodeOutputs; i++) t.DecodeOut[i] = item.DecodeOut[i];
        }

        t.ExploreProb = item.ExploreProb;
        t.Forced      = item.ActionForced ? 1 : 0;
        t.Group       = ctx.Group;
        t.HasBias     = item.HasBias ? 1 : 0;
        if (item.HasBias)
            for (int i = 0; i < ac; i++) t.Bias[i] = item.Bias[i];

        int idx = _tickets.Length;
        _tickets.Add(t);

        if (idx == _ticketOwners.Length)
            Array.Resize(ref _ticketOwners, Math.Max(_ticketOwners.Length << 1, idx + 1));
        _ticketOwners[idx] = ctx;
    }

    private static int ResolveBpttSteps(DelayedItem ticket, PerceptronContext ctx)
    {
        int   slot   = ticket.BpttSlot;
        int   stamp  = ticket.BpttStamp;
        int[] stamps = ctx.SlotStamp;

        if (stamps[slot] != stamp)
        {
            ctx.Diagnostics.RecordStaleSlotDrop();
            return 0;
        }

        int history = ctx.HistoryDepth;
        int max     = Math.Min(ctx.BpttCount, ctx.TruncWindow);
        for (int step = 1; step < max; step++)
        {
            int t = slot - step;
            if (t < 0) t += history;
            if (stamps[t] != stamp - step) return step;
        }
        return max;
    }

    private void EnsureTrainingBuffers(KernelLayout* k)
    {
        if (_accum.IsCreated) return;

        _threads = JobsUtility.ThreadIndexCount;

        _accum          = new NativeArray<float>(_threads * k->ParamTotal,  Allocator.Persistent, NativeArrayOptions.ClearMemory);
        _scratch        = new NativeArray<float>(_threads * k->ParamTotal,  Allocator.Persistent, NativeArrayOptions.ClearMemory);
        _work           = new NativeArray<float>(_threads * k->WorkStride,  Allocator.Persistent, NativeArrayOptions.ClearMemory);
        _accumTouched   = new NativeArray<byte>(_threads * k->NeuronTotal,  Allocator.Persistent, NativeArrayOptions.ClearMemory);
        _scratchTouched = new NativeArray<byte>(_threads * k->NeuronTotal,  Allocator.Persistent, NativeArrayOptions.ClearMemory);
        _contrib        = new NativeArray<int>(_threads,                   Allocator.Persistent, NativeArrayOptions.ClearMemory);
        _applyNonFinite = new NativeArray<int>(k->NeuronTotal,             Allocator.Persistent, NativeArrayOptions.ClearMemory);
    }

    private void EnsureGroupBuffers(KernelLayout* k)
    {
        if (_groupAccum.IsCreated) return;

        int slots = _threads * GradientConflict.Groups;
        _groupAccum   = new NativeArray<float>(slots * k->ParamTotal, Allocator.Persistent, NativeArrayOptions.ClearMemory);
        _groupTouched = new NativeArray<byte>(slots * k->NeuronTotal, Allocator.Persistent, NativeArrayOptions.ClearMemory);
        _groupContrib = new NativeArray<int>(slots,                   Allocator.Persistent, NativeArrayOptions.ClearMemory);
    }

    internal unsafe void AccumulateGroupConflict(GradientConflict result)
    {
        if (!_groupAccum.IsCreated) return;

        const int G = GradientConflict.Groups;
        var k       = KernelPtr;
        int stride  = k->ParamTotal;
        int neurons = k->NeuronTotal;
        int slots   = _threads * G;
        float* acc  = (float*)_groupAccum.GetUnsafePtr();
        byte*  tch  = (byte*)_groupTouched.GetUnsafePtr();
        int*   cnt  = (int*)_groupContrib.GetUnsafePtr();

        float** sums   = stackalloc float*[G];
        int*    totals = stackalloc int[G];
        for (int g = 0; g < G; g++)
        {
            sums[g]   = null;
            totals[g] = 0;
            for (int th = 0; th < _threads; th++)
            {
                int slot = th * G + g;
                if (cnt[slot] == 0) continue;

                float* a = acc + (long)slot * stride;
                totals[g] += cnt[slot];
                if (sums[g] == null) { sums[g] = a; continue; }
                float* dst = sums[g];
                for (int i = 0; i < stride; i++) dst[i] += a[i];
            }
        }

        for (int a = 0; a < G; a++)
        {
            if (sums[a] == null) continue;
            result.Count[a] += totals[a];
            for (int b = a; b < G; b++)
            {
                if (sums[b] == null) continue;
                double dot = 0d;
                float* pa = sums[a];
                float* pb = sums[b];
                for (int i = 0; i < stride; i++) dot += (double)pa[i] * pb[i];
                if (a == b) result.Sq[a] += dot;
                else result.Dot[a * G + b] += dot;
            }
        }

        for (int slot = 0; slot < slots; slot++)
        {
            if (cnt[slot] == 0) continue;
            UnsafeUtility.MemClear(acc + (long)slot * stride, (long)stride * sizeof(float));
            UnsafeUtility.MemClear(tch + (long)slot * neurons, neurons);
            cnt[slot] = 0;
        }
    }

    internal JobHandle ScheduleTraining(float clipEps, bool groups = false)
    {
        int n = _tickets.IsCreated ? _tickets.Length : 0;
        if (n == 0) return default;

        EnsureNative();
        var k = KernelPtr;
        EnsureTrainingBuffers(k);
        if (groups) EnsureGroupBuffers(k);

        if (!_results.IsCreated || _results.Length < n)
        {
            int cap = Math.Max(_results.IsCreated ? _results.Length << 1 : 0, n);
            if (_results.IsCreated) _results.Dispose();
            _results = new NativeArray<TrainResult>(cap, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        var tp = (TrainTicket*)_tickets.GetUnsafePtr();
        for (int i = 0; i < n; i++) tp[i].Ctx = _ticketOwners[i].Ptr;

        return new PerceptronTrainJob
        {
            Tickets              = _tickets.AsArray(),
            Results              = _results,
            Layout               = k,
            W                    = (float*)_wN.GetUnsafeReadOnlyPtr(),
            B                    = (float*)_bN.GetUnsafeReadOnlyPtr(),
            Accum                = (float*)_accum.GetUnsafePtr(),
            Scratch              = (float*)_scratch.GetUnsafePtr(),
            Work                 = (float*)_work.GetUnsafePtr(),
            AccumTouched         = (byte*)_accumTouched.GetUnsafePtr(),
            ScratchTouched       = (byte*)_scratchTouched.GetUnsafePtr(),
            Contrib              = (int*)_contrib.GetUnsafePtr(),
            GroupAccum           = groups ? (float*)_groupAccum.GetUnsafePtr() : null,
            GroupTouched         = groups ? (byte*)_groupTouched.GetUnsafePtr() : null,
            GroupContrib         = groups ? (int*)_groupContrib.GetUnsafePtr() : null,
            Groups               = GradientConflict.Groups,
            ParamStride          = k->ParamTotal,
            WorkStride           = k->WorkStride,
            NeuronTotal          = k->NeuronTotal,
            ClipEps              = clipEps,
            OptimizerMaxGradNorm = OptimizerMaxGradNorm,
        }.Schedule(n, 1);
    }

    internal void CompleteTraining()
    {
        int n = _tickets.IsCreated ? _tickets.Length : 0;
        if (n == 0) return;

        for (int i = 0; i < n; i++)
        {
            var r   = _results[i];
            var ctx = _ticketOwners[i];
            _ticketOwners[i] = null;

            if (r.Status == 1) ctx.Diagnostics.RecordGradientNorm(r.Norm);
            if (r.NonFinite > 0) ctx.Diagnostics.RecordNonFiniteGradient(r.NonFinite);
        }

        _tickets.Clear();
    }

    internal JobHandle ScheduleApply(float lr, float weightDecay, in PlasticitySettings plasticity)
    {
        if (!_contrib.IsCreated) return default;

        int contributions = 0;
        for (int th = 0; th < _threads; th++) contributions += _contrib[th];
        if (contributions == 0) return default;

        EnsureNative();
        var k = KernelPtr;
        int neurons = k->NeuronTotal;
        _pendingApplyNeurons = neurons;

        return new PerceptronApplyJob
        {
            Layout       = k,
            W            = WeightsPtr,
            B            = BiasesPtr,
            Accum        = (float*)_accum.GetUnsafePtr(),
            AccumTouched = (byte*)_accumTouched.GetUnsafePtr(),
            NonFinite    = (int*)_applyNonFinite.GetUnsafePtr(),
            Threads      = _threads,
            ParamStride  = k->ParamTotal,
            NeuronTotal  = neurons,
            Inv          = lr / contributions,
            WeightDecay  = weightDecay,
            GradMag      = plasticity.Track ? GradientMagnitudes(neurons) : null,
            InvCount     = 1f / contributions,
        }.Schedule(neurons, 8);
    }

    internal void FinishApply(BrainDiagnostics diag, in PlasticitySettings plasticity)
    {
        int neurons = _pendingApplyNeurons;
        if (neurons == 0) return;
        _pendingApplyNeurons = 0;

        int nonFinite = 0;
        for (int i = 0; i < neurons; i++) nonFinite += _applyNonFinite[i];
        for (int th = 0; th < _threads; th++) _contrib[th] = 0;

        if (nonFinite > 0) diag?.RecordNonFiniteGradient(nonFinite);

        WeightVersion++;
        _managedStale = true;

        if (plasticity.Track) StepPlasticity(in plasticity);
    }

    public void ApplyAccumulatedGradients(float lr, float weightDecay, BrainDiagnostics diag, in PlasticitySettings plasticity = default)
    {
        JobHandle handle = ScheduleApply(lr, weightDecay, in plasticity);
        if (_pendingApplyNeurons == 0) return;
        handle.Complete();
        FinishApply(diag, in plasticity);
    }

    private int RouletteWheelSelection(ReadOnlySpan<float> probs, int count)
    {
        float pick = RavineRandom.RangeFloat(), cum = 0f;
        for (int i = 0; i < count; i++)
        {
            cum += probs[i];
            if (pick <= cum) return i;
        }
        return count - 1;
    }

    private static float CalculateOutputEntropy(ReadOnlySpan<float> outputs, int count)
    {
        float e = 0f;
        for (int i = 0; i < count; i++)
            if (outputs[i] > 1e-8f) e -= outputs[i] * MathF.Log(outputs[i]);
        return e;
    }

    internal static float SampleGaussian()
    {
        float u1 = RavineRandom.RangeFloat(0.0001f, 0.9999f);
        float u2 = RavineRandom.RangeFloat(0.0001f, 0.9999f);
        return MathF.Sqrt(-2f * MathF.Log(u1)) * MathF.Cos(2f * MathF.PI * u2);
    }

    public static float DiscountTime(float gammaPerSecond, float seconds)
        => seconds <= 0f ? 1f : Unity.Mathematics.math.exp(Unity.Mathematics.math.log(gammaPerSecond) * seconds);

    public static float TerminalReward(float evaluation, float penalty, float gammaPerSecond, float seconds)
        => evaluation + penalty * DiscountTime(gammaPerSecond, seconds);

    public static float Softplus(float x)
        => x > 20f ? x : MathF.Log(1f + MathF.Exp(x));

    private void InitWeightsAndBiases(float bRange)
    {
        _wt = new float[_layout.WeightTotal];
        _bt = new float[_layout.BiasTotal];

        int L = _layout.L;
        for (int l = 0; l < L; l++)
        {
            int neurons = _layout.LayerSizes[l + 1];
            for (int n = 0; n < neurons; n++)
                NeuronRecycler.InitIncoming(_wt, _bt, _layout, l, n, bRange);
        }

        _nativeStale = true;
    }

    private void CloneWeights(DelayedPerceptron src)
    {
        src.SyncManaged();
        _wt = new float[src._wt.Length];
        _bt = new float[src._bt.Length];
        Array.Copy(src._wt, _wt, _wt.Length);
        Array.Copy(src._bt, _bt, _bt.Length);
        _nativeStale = true;
    }

    public GeneticParameters GetGeneticParameters(PerceptronContext ctx) => ctx.Params;

    public void Dispose()
    {
        if (_wN.IsCreated)             _wN.Dispose();
        if (_bN.IsCreated)             _bN.Dispose();
        if (_kernel.IsCreated)         _kernel.Dispose();
        if (_tickets.IsCreated)        _tickets.Dispose();
        if (_results.IsCreated)        _results.Dispose();
        if (_accum.IsCreated)          _accum.Dispose();
        if (_scratch.IsCreated)        _scratch.Dispose();
        if (_work.IsCreated)           _work.Dispose();
        if (_accumTouched.IsCreated)   _accumTouched.Dispose();
        if (_scratchTouched.IsCreated) _scratchTouched.Dispose();
        if (_contrib.IsCreated)        _contrib.Dispose();
        if (_applyNonFinite.IsCreated) _applyNonFinite.Dispose();
        if (_groupAccum.IsCreated)     _groupAccum.Dispose();
        if (_groupTouched.IsCreated)   _groupTouched.Dispose();
        if (_groupContrib.IsCreated)   _groupContrib.Dispose();
        if (_gradMag.IsCreated)        _gradMag.Dispose();
        _nativeStale = true;
    }
}
