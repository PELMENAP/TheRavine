using System;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;

namespace TheRavine.EntitySystem.Biosphere
{
    public sealed class BiosphereSystem : IDisposable
    {
        private static readonly ProfilerMarker TickMarker = new("BiosphereSystem.Tick");

        private readonly ChemistryTable _table;
        private readonly LongDictionary<ChunkBiosphere> _byKey = new(16);
        private ChunkBiosphere[] _active = new ChunkBiosphere[16];
        private NativeArray<JobHandle> _handles;
        private long[] _keys = new long[16];
        private int _count;
        private int _stamp;
        private bool _disposed;

        public int ChunkCount => _count;
        public ChemistryTable Table => _table;

        public BiosphereSystem(SimulationRules rules)
        {
            _table   = ChemistryTable.Build(rules);
            _handles = new NativeArray<JobHandle>(16, Allocator.Persistent);
            if (_table.Rejected > 0)
                RavineLog.Warning($"[Biosphere] {_table.Rejected} reaction(s) rejected: unbalanced elements or bad substance index");
        }

        public void Tick(float dt, ChunkFoodIndex index)
        {
            if (_disposed || index == null || !(dt > 0f)) return;
            using var _ = TickMarker.Auto();

            ref readonly var p = ref SimulationRules.Frame.Biosphere;
            ChemistryView view = _table.View;

            SyncChunks(index, in p, in view);
            if (_count == 0) return;

            if (_handles.Length < _count)
            {
                _handles.Dispose();
                _handles = new NativeArray<JobHandle>(math.ceilpow2(_count), Allocator.Persistent);
            }

            for (int i = 0; i < _count; i++)
                _handles[i] = _active[i].Schedule(in view, dt, p.ReactionMinExtent, true, default);

            JobHandle.CombineDependencies(_handles.GetSubArray(0, _count)).Complete();
        }

        private void SyncChunks(ChunkFoodIndex index, in BiosphereParams p, in ChemistryView view)
        {
            int n = index.CopyChunkKeys(ref _keys);
            _stamp++;

            for (int i = 0; i < n; i++)
            {
                long key = _keys[i];
                if (!_byKey.TryGetValue(key, out ChunkBiosphere chunk))
                {
                    chunk = new ChunkBiosphere(key, p.FieldSide, in view);
                    _byKey[key] = chunk;
                    if (_count == _active.Length) Array.Resize(ref _active, _count << 1);
                    _active[_count++] = chunk;
                }
                chunk.Stamp = _stamp;
            }

            for (int i = _count - 1; i >= 0; i--)
            {
                ChunkBiosphere chunk = _active[i];
                if (chunk.Stamp == _stamp) continue;
                _byKey.Remove(chunk.Key);
                chunk.Dispose();
                _active[i] = _active[--_count];
                _active[_count] = null;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            for (int i = 0; i < _count; i++) _active[i].Dispose();
            _count = 0;
            _byKey.Clear();
            if (_handles.IsCreated) _handles.Dispose();
            _table.Dispose();
        }
    }
}
