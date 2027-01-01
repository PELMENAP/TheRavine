using System;
using Unity.Collections;
using Unity.Mathematics;

public sealed class ColonyRegistry : IDisposable
{
    public const int MaxColonies = byte.MaxValue + 1;

    private ColonyState[] _colonies = Array.Empty<ColonyState>();
    private int _count;
    private int _nextId;
    private NativeArray<ColonyFieldView> _views;

    public int LastId => _nextId;
    public int Count => _count;
    public ColonyState this[int index] => _colonies[index];
    public NativeArray<ColonyFieldView> Views => _views;

    internal void RestoreLastId(int id) => _nextId = id;

    public ColonyState Add(float2 position, SharedHierarchicalBrain brain, int memberCapacity, bool wild = false,
        TheRavine.Base.PopulationSnapshot.Colony? saved = null, ColonyArm? arm = null, CrossoverMode? crossover = null,
        int brainSlot = -1, bool ownsBrain = true)
    {
        if (_count >= MaxColonies)
            throw new InvalidOperationException($"ColonyRegistry: превышен лимит {MaxColonies} колоний");

        if (_count == _colonies.Length) Array.Resize(ref _colonies, math.max(4, _colonies.Length << 1));

        var colony = new ColonyState(this, _count, saved?.Id ?? ++_nextId, position, brain, memberCapacity, wild, saved, arm, crossover, brainSlot, ownsBrain);
        _colonies[_count++] = colony;
        RebuildViews();
        return colony;
    }

    public bool TryGetById(int colonyId, out ColonyState colony)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_colonies[i].ColonyId != colonyId) continue;
            colony = _colonies[i];
            return true;
        }
        colony = null;
        return false;
    }

    public int CivilCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < _count; i++) if (!_colonies[i].IsWild) n++;
            return n;
        }
    }

    public ColonyState Nearest(float2 p)
    {
        ColonyState best = null;
        float bestD = float.MaxValue;
        for (int i = 0; i < _count; i++)
        {
            if (_colonies[i].IsWild) continue;
            float d = math.distancesq(_colonies[i].Nest.Position, p);
            if (d >= bestD) continue;
            bestD = d;
            best  = _colonies[i];
        }
        return best;
    }

    public ColonyState NestAt(float2 p)
    {
        var colony = Nearest(p);
        return colony != null && colony.Nest.Contains(p) ? colony : null;
    }

    public void RefreshViews() => RebuildViews();

    private void RebuildViews()
    {
        if (!_views.IsCreated || _views.Length < _count)
        {
            if (_views.IsCreated) _views.Dispose();
            _views = new NativeArray<ColonyFieldView>(math.max(_colonies.Length, 1), Allocator.Persistent);
        }
        for (int i = 0; i < _count; i++) _views[i] = _colonies[i].Nest.View;
    }

    public void Dispose()
    {
        for (int i = 0; i < _count; i++)
        {
            _colonies[i].Dispose();
            _colonies[i] = null;
        }
        _count = 0;
        if (_views.IsCreated) _views.Dispose();
    }
}
