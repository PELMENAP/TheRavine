using System;
using Unity.Mathematics;

public sealed class KnowledgeSystem : IAgentSoaTable
{
    public const int Features = 8;
    public const int AtNestFeature = 2;
    public const int Observations = 32;
    public const int MinObservations = 8;
    private const int Stride = Features + 1;
    // Best, taught, and the one that was best before trust put a worse one in its place.
    private const int Slots = 3;
    private const int Yielded = 2;
    private const int Nodes = KnowledgeMath.MaxNodes;
    private const byte Paid = 2;

    private readonly float[] _obs;
    private readonly int[]   _obsHead;
    private readonly int[]   _obsCount;
    private readonly float[] _pendingX;
    private readonly float[] _pendingEnergy;
    private readonly float[] _pendingTime;
    private readonly byte[]  _hasPending;
    private readonly float[] _nextObserve;
    private readonly float[] _nextSearch;
    private readonly byte[]  _ops;
    private readonly float[] _args;
    private readonly byte[]  _nodes;
    // Hand-overs since the expression was found, per slot; 0 for one the creature found itself.
    private readonly ushort[] _depth;
    // What the brain is told: tanh of the prediction, tanh of its gain at the nest, 1 with an expression.
    private readonly float3[] _belief;
    // 0: nothing taught; 1: taught for free; 2: taught for money and not yet judged.
    private readonly byte[]  _taught;
    // The search's verdict on a paid teaching: 1 refused, 2 accepted, until it is taken.
    private readonly byte[]  _verdict;
    private readonly byte[]  _scratchOps  = new byte[Nodes];
    private readonly float[] _scratchArgs = new float[Nodes];
    private readonly float[] _row = new float[Features];

    public int Capacity { get; }
    public long Accepted { get; private set; }
    public long Transmitted { get; private set; }
    public double RewardSum { get; private set; }

    public KnowledgeSystem(int capacity)
    {
        Capacity       = Math.Max(capacity, 1);
        _obs           = new float[Capacity * Observations * Stride];
        _obsHead       = new int[Capacity];
        _obsCount      = new int[Capacity];
        _pendingX      = new float[Capacity * Features];
        _pendingEnergy = new float[Capacity];
        _pendingTime   = new float[Capacity];
        _hasPending    = new byte[Capacity];
        _nextObserve   = new float[Capacity];
        _nextSearch    = new float[Capacity];
        _ops           = new byte[Capacity * Slots * Nodes];
        _args          = new float[Capacity * Slots * Nodes];
        _nodes         = new byte[Capacity * Slots];
        _depth         = new ushort[Capacity * Slots];
        _belief        = new float3[Capacity];
        _taught        = new byte[Capacity];
        _verdict       = new byte[Capacity];
    }

    public void Reset(int index)
    {
        if ((uint)index >= (uint)Capacity) return;
        _obsHead[index] = 0;
        _obsCount[index] = 0;
        _hasPending[index] = 0;
        _nextObserve[index] = 0f;
        _nextSearch[index] = 0f;
        _taught[index] = 0;
        _verdict[index] = 0;
        _nodes[index * Slots] = 0;
        _nodes[index * Slots + 1] = 0;
        _nodes[index * Slots + Yielded] = 0;
        _depth[index * Slots] = 0;
        _depth[index * Slots + 1] = 0;
        _belief[index] = float3.zero;
    }

    public void RemoveSwapBack(int index, int last)
    {
        if ((uint)index >= (uint)Capacity || (uint)last >= (uint)Capacity) return;
        if (index != last)
        {
            Array.Copy(_obs, last * Observations * Stride, _obs, index * Observations * Stride, Observations * Stride);
            Array.Copy(_pendingX, last * Features, _pendingX, index * Features, Features);
            Array.Copy(_ops, last * Slots * Nodes, _ops, index * Slots * Nodes, Slots * Nodes);
            Array.Copy(_args, last * Slots * Nodes, _args, index * Slots * Nodes, Slots * Nodes);
            _obsHead[index]       = _obsHead[last];
            _obsCount[index]      = _obsCount[last];
            _pendingEnergy[index] = _pendingEnergy[last];
            _pendingTime[index]   = _pendingTime[last];
            _hasPending[index]    = _hasPending[last];
            _nextObserve[index]   = _nextObserve[last];
            _nextSearch[index]    = _nextSearch[last];
            _taught[index]        = _taught[last];
            _verdict[index]       = _verdict[last];
            _nodes[index * Slots]     = _nodes[last * Slots];
            _nodes[index * Slots + 1] = _nodes[last * Slots + 1];
            _nodes[index * Slots + Yielded] = _nodes[last * Slots + Yielded];
            _depth[index * Slots]     = _depth[last * Slots];
            _depth[index * Slots + 1] = _depth[last * Slots + 1];
            _belief[index]        = _belief[last];
        }
        Reset(last);
    }

    public int ObservationCount(int index) => (uint)index < (uint)Capacity ? _obsCount[index] : 0;

    public int BestNodes(int index) => (uint)index < (uint)Capacity ? _nodes[index * Slots] : 0;

    public bool HasTaught(int index) => (uint)index < (uint)Capacity && _taught[index] != 0;

    public int Depth(int index) => (uint)index < (uint)Capacity ? _depth[index * Slots] : 0;

    public float3 Belief(int index) => (uint)index < (uint)Capacity ? _belief[index] : float3.zero;

    public ulong Structure(int index)
        => KnowledgeMath.Structure(new ReadOnlySpan<byte>(_ops, index * Slots * Nodes, Nodes),
            new ReadOnlySpan<float>(_args, index * Slots * Nodes, Nodes), BestNodes(index));

    // For a checkpoint; allocates.
    public bool TryCopyBest(int index, out byte[] ops, out float[] args)
    {
        ops = null;
        args = null;
        int n = BestNodes(index);
        if (n == 0) return false;
        int at = index * Slots * Nodes;
        ops  = _ops.AsSpan(at, n).ToArray();
        args = _args.AsSpan(at, n).ToArray();
        return true;
    }

    public bool TryRestore(int index, ReadOnlySpan<byte> ops, ReadOnlySpan<float> args, int depth)
    {
        if ((uint)index >= (uint)Capacity || ops.Length != args.Length || !KnowledgeMath.IsValid(ops, args, ops.Length, Features)) return false;
        int at = index * Slots * Nodes;
        ops.CopyTo(_ops.AsSpan(at, Nodes));
        args.CopyTo(_args.AsSpan(at, Nodes));
        _nodes[index * Slots] = (byte)ops.Length;
        _nodes[index * Slots + Yielded] = 0;
        _depth[index * Slots] = (ushort)math.clamp(depth, 0, ushort.MaxValue);
        RefreshBelief(index);
        return true;
    }

    // Whether the held expression does worse than the plain mean on the newest samples, by the split of Search. For the log only.
    public bool TryJudge(int index, out bool wrong)
    {
        wrong = false;
        int bestCount = BestNodes(index);
        int n = ObservationCount(index);
        if (bestCount == 0 || n < MinObservations) return false;

        int fit = Split(n);
        int at = index * Slots * Nodes;
        SumSquared(index, n, new ReadOnlySpan<byte>(_ops, at, Nodes), new ReadOnlySpan<float>(_args, at, Nodes), bestCount, fit,
            out _, out float bestHold, out bool ok);
        ConstSquared(index, n, FitMean(index, n, fit), fit, out _, out float meanHold);
        wrong = !ok || bestHold > meanHold;
        return true;
    }

    private void RefreshBelief(int index)
    {
        _belief[index] = float3.zero;
        if (BestNodes(index) == 0) return;
        _belief[index].z = 1f;
        if (_hasPending[index] == 0) return;

        for (int f = 0; f < Features; f++) _row[f] = _pendingX[index * Features + f];
        float now = Predict(index, _row);
        _row[AtNestFeature] = 1f;
        float home = Predict(index, _row);
        _row[AtNestFeature] = 0f;
        float away = Predict(index, _row);
        if (!math.isfinite(now) || !math.isfinite(home) || !math.isfinite(away)) return;
        _belief[index].x = math.tanh(now);
        _belief[index].y = math.tanh(home - away);
    }

    public float Predict(int index, ReadOnlySpan<float> x)
    {
        int n = BestNodes(index);
        if (n == 0 || x.Length < Features) return float.NaN;
        return KnowledgeMath.Evaluate(new ReadOnlySpan<byte>(_ops, index * Slots * Nodes, Nodes),
            new ReadOnlySpan<float>(_args, index * Slots * Nodes, Nodes), n, x);
    }

    public bool ObserveDue(int index, float now) => (uint)index < (uint)Capacity && now >= _nextObserve[index];

    public void Observe(int index, float now, ReadOnlySpan<float> x, float energy, float maxEnergy, in SimulationRules.RulesFrame r)
    {
        if ((uint)index >= (uint)Capacity || x.Length < Features || now < _nextObserve[index]) return;
        _nextObserve[index] = now + r.KnowledgeObserveInterval;

        if (_hasPending[index] != 0)
        {
            float dt = now - _pendingTime[index];
            if (dt > 1e-3f && maxEnergy > 0f)
            {
                float y = (energy - _pendingEnergy[index]) / (maxEnergy * dt) * r.KnowledgeTargetScale;
                if (math.isfinite(y)) Push(index, y);
            }
        }

        for (int f = 0; f < Features; f++) _pendingX[index * Features + f] = x[f];
        _pendingEnergy[index] = energy;
        _pendingTime[index]   = now;
        _hasPending[index]    = 1;
        RefreshBelief(index);
    }

    public void Push(int index, ReadOnlySpan<float> x, float y)
    {
        for (int f = 0; f < Features; f++) _pendingX[index * Features + f] = x[f];
        Push(index, y);
    }

    private void Push(int index, float y)
    {
        int head = _obsHead[index];
        int at = (index * Observations + head) * Stride;
        for (int f = 0; f < Features; f++) _obs[at + f] = _pendingX[index * Features + f];
        _obs[at + Features] = y;
        _obsHead[index] = (head + 1) % Observations;
        if (_obsCount[index] < Observations) _obsCount[index]++;
    }

    private static int Split(int samples) => samples - math.max(2, samples / 4);

    private float FitMean(int index, int n, int fit)
    {
        double mean = 0d;
        for (int j = 0; j < fit; j++) mean += Target(index, n, j);
        return (float)(mean / fit);
    }

    // Obedience is trust in a teacher: it lets a freely taught expression be somewhat worse than the learner's own data ask for.
    public float Search(int index, float now, in SimulationRules.RulesFrame r, float obedience = GeneticParameters.NeutralObedience)
    {
        if ((uint)index >= (uint)Capacity || now < _nextSearch[index]) return 0f;
        _nextSearch[index] = now + r.KnowledgeSearchInterval;
        int n = _obsCount[index];
        if (n < MinObservations) return 0f;

        int fit  = Split(n);
        int hold = n - fit;
        float baseConst = FitMean(index, n, fit);

        int bestBase = index * Slots * Nodes;
        int bestCount = _nodes[index * Slots];
        int count;
        float slack = 0f;
        ushort depth = 0;
        if (_taught[index] != 0)
        {
            if (_taught[index] == Paid) _verdict[index] = 1;
            else if (r.BeliefsEnabled) slack = r.KnowledgeTaughtSlack * obedience;
            _taught[index] = 0;
            depth = _depth[index * Slots + 1];
            count = _nodes[index * Slots + 1];
            // Hearing one's own belief from another changes nothing.
            if (SameAsBest(index, count)) return 0f;
            Array.Copy(_ops, bestBase + Nodes, _scratchOps, 0, count);
            Array.Copy(_args, bestBase + Nodes, _scratchArgs, 0, count);
        }
        else
        {
            if (bestCount > 0)
            {
                Array.Copy(_ops, bestBase, _scratchOps, 0, bestCount);
                Array.Copy(_args, bestBase, _scratchArgs, 0, bestCount);
                count = bestCount;
            }
            else
            {
                _scratchOps[0] = KnowledgeMath.OpConst;
                _scratchArgs[0] = baseConst;
                count = 1;
            }
            count = KnowledgeMath.Mutate(_scratchOps, _scratchArgs, count, Features, r.KnowledgeConstScale);
        }
        if (!KnowledgeMath.IsValid(_scratchOps, _scratchArgs, count, Features)) return 0f;

        SumSquared(index, n, new ReadOnlySpan<byte>(_scratchOps), new ReadOnlySpan<float>(_scratchArgs), count, fit,
            out float candFit, out float candHold, out bool candOk);
        if (!candOk) return 0f;

        float bestFit, bestHold;
        int   incumbent;
        if (bestCount > 0)
        {
            SumSquared(index, n, new ReadOnlySpan<byte>(_ops, bestBase, Nodes), new ReadOnlySpan<float>(_args, bestBase, Nodes),
                bestCount, fit, out bestFit, out bestHold, out bool bestOk);
            if (!bestOk) { bestFit = float.MaxValue; bestHold = float.MaxValue; }
            incumbent = bestCount;
        }
        else
        {
            ConstSquared(index, n, baseConst, fit, out bestFit, out bestHold);
            incumbent = 1;
        }
        ConstSquared(index, n, baseConst, fit, out _, out float baseHold);

        float jCandFit  = KnowledgeMath.ModelCost(count, r.KnowledgeNodeCost) + KnowledgeMath.DataCost(candFit, fit, r.KnowledgeNoiseFloor);
        float jBestFit  = KnowledgeMath.ModelCost(incumbent, r.KnowledgeNodeCost) + KnowledgeMath.DataCost(bestFit, fit, r.KnowledgeNoiseFloor);
        float jCandHold = KnowledgeMath.ModelCost(count, r.KnowledgeNodeCost) + KnowledgeMath.DataCost(candHold, hold, r.KnowledgeNoiseFloor);
        float jBestHold = KnowledgeMath.ModelCost(incumbent, r.KnowledgeNodeCost) + KnowledgeMath.DataCost(bestHold, hold, r.KnowledgeNoiseFloor);
        float jBaseHold = KnowledgeMath.ModelCost(1, r.KnowledgeNodeCost) + KnowledgeMath.DataCost(baseHold, hold, r.KnowledgeNoiseFloor);

        if (!(jCandFit + r.KnowledgeMinGain < jBestFit + slack) || !(jCandHold <= jBestHold + slack)) return 0f;
        bool onTrust = !(jCandFit + r.KnowledgeMinGain < jBestFit) || !(jCandHold <= jBestHold);
        if (onTrust) Yield(index, bestCount, baseConst);

        Array.Copy(_scratchOps, 0, _ops, bestBase, count);
        Array.Copy(_scratchArgs, 0, _args, bestBase, count);
        _nodes[index * Slots] = (byte)count;
        _depth[index * Slots] = depth;
        RefreshBelief(index);
        Accepted++;
        if (_verdict[index] == 1) _verdict[index] = 2;

        // Trust is not paid, nor is finding again what it gave up: on the present samples only a gain over that counts.
        if (onTrust) return 0f;
        float paidFrom = math.min(jBestHold, YieldedScore(index, n, fit, in r));
        if (jCandHold <= paidFrom) _nodes[index * Slots + Yielded] = 0;
        if (!(jCandHold < jBaseHold)) return 0f;
        float reward = math.min(r.KnowledgeRewardScale * math.max(0f, paidFrom - jCandHold) / hold, r.KnowledgeRewardCap);
        RewardSum += reward;
        return reward;
    }

    // Keeps the oldest one until the creature has done better than it. Without a formula the plain mean stands in.
    private void Yield(int index, int bestCount, float mean)
    {
        if (_nodes[index * Slots + Yielded] != 0) return;
        int best = index * Slots * Nodes;
        int at = best + Yielded * Nodes;
        if (bestCount == 0)
        {
            _ops[at] = KnowledgeMath.OpConst;
            _args[at] = mean;
            bestCount = 1;
        }
        else
        {
            Array.Copy(_ops, best, _ops, at, bestCount);
            Array.Copy(_args, best, _args, at, bestCount);
        }
        _nodes[index * Slots + Yielded] = (byte)bestCount;
    }

    private float YieldedScore(int index, int n, int fit, in SimulationRules.RulesFrame r)
    {
        int count = _nodes[index * Slots + Yielded];
        if (count == 0) return float.MaxValue;
        int at = index * Slots * Nodes + Yielded * Nodes;
        SumSquared(index, n, new ReadOnlySpan<byte>(_ops, at, Nodes), new ReadOnlySpan<float>(_args, at, Nodes), count, fit,
            out _, out float holdSq, out bool ok);
        return ok ? KnowledgeMath.ModelCost(count, r.KnowledgeNodeCost) + KnowledgeMath.DataCost(holdSq, n - fit, r.KnowledgeNoiseFloor) : float.MaxValue;
    }

    public bool TryTakeVerdict(int index, out bool accepted)
    {
        accepted = false;
        if ((uint)index >= (uint)Capacity || _verdict[index] == 0) return false;
        accepted = _verdict[index] == 2;
        _verdict[index] = 0;
        return true;
    }

    // A paid teaching keeps its slot until the learner has judged it.
    public bool Teach(int from, int to, in SimulationRules.RulesFrame r, bool paid = false)
    {
        if ((uint)from >= (uint)Capacity || (uint)to >= (uint)Capacity || from == to || (!paid && _taught[to] == Paid)) return false;
        int count = _nodes[from * Slots];
        if (count == 0) return false;
        int src = from * Slots * Nodes;
        int dst = to * Slots * Nodes + Nodes;
        Array.Copy(_ops, src, _ops, dst, count);
        Array.Copy(_args, src, _args, dst, count);
        for (int k = 0; k < count; k++)
            if (_ops[dst + k] == KnowledgeMath.OpConst && RavineRandom.RangeFloat() < r.KnowledgeCopyError)
                _args[dst + k] += RavineRandom.RangeFloat(-1f, 1f) * r.KnowledgeConstScale;
        _nodes[to * Slots + 1] = (byte)count;
        _depth[to * Slots + 1] = (ushort)math.min(_depth[from * Slots] + 1, ushort.MaxValue);
        _taught[to] = paid ? Paid : (byte)1;
        Transmitted++;
        return true;
    }

    private bool SameAsBest(int index, int count)
    {
        if (count != _nodes[index * Slots]) return false;
        int best = index * Slots * Nodes;
        return _ops.AsSpan(best, count).SequenceEqual(_ops.AsSpan(best + Nodes, count))
            && _args.AsSpan(best, count).SequenceEqual(_args.AsSpan(best + Nodes, count));
    }

    private float Target(int index, int n, int j)
        => _obs[Row(index, n, j) + Features];

    private int Row(int index, int n, int j)
        => (index * Observations + (_obsHead[index] - n + j + Observations) % Observations) * Stride;

    private void SumSquared(int index, int n, ReadOnlySpan<byte> ops, ReadOnlySpan<float> args, int count, int fit,
        out float fitSq, out float holdSq, out bool ok)
    {
        double f = 0d, h = 0d;
        ok = true;
        for (int j = 0; j < n; j++)
        {
            int at = Row(index, n, j);
            for (int k = 0; k < Features; k++) _row[k] = _obs[at + k];
            float p = KnowledgeMath.Evaluate(ops, args, count, _row);
            if (!math.isfinite(p)) { ok = false; break; }
            float d = p - _obs[at + Features];
            if (j < fit) f += d * d; else h += d * d;
        }
        fitSq  = (float)math.min(f, float.MaxValue);
        holdSq = (float)math.min(h, float.MaxValue);
        ok &= math.isfinite(fitSq) && math.isfinite(holdSq);
    }

    private void ConstSquared(int index, int n, float c, int fit, out float fitSq, out float holdSq)
    {
        double f = 0d, h = 0d;
        for (int j = 0; j < n; j++)
        {
            float d = c - Target(index, n, j);
            if (j < fit) f += d * d; else h += d * d;
        }
        fitSq  = (float)f;
        holdSq = (float)h;
    }
}
