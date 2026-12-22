using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using TheRavine.Extensions;
using TheRavine.Generator;

namespace TheRavine.EntitySystem.Critters
{
    // Which chunks have an observer within a distance. Every agent and every player counts, by one rule.
    public sealed class NearChunks : IDisposable
    {
        private NativeArray<float2> _observers = new(16, Allocator.Persistent);
        private NativeArray<long>   _keys = new(16, Allocator.Persistent);
        private NativeArray<byte>   _near = new(16, Allocator.Persistent);

        public NativeArray<byte> Near => _near;

        // Room for this many chunk keys; the caller writes them, then calls Refresh. Never while a job reads Near.
        public NativeArray<long> Keys(int count)
        {
            if (_keys.Length < count)
            {
                _keys.Dispose();
                _near.Dispose();
                _keys = new NativeArray<long>(math.ceilpow2(count), Allocator.Persistent);
                _near = new NativeArray<byte>(_keys.Length, Allocator.Persistent);
            }
            return _keys;
        }

        public void Refresh(ICritterObserverSource source, int count, float distance)
        {
            int total = source.ObserverCount;
            if (_observers.Length < total)
            {
                _observers.Dispose();
                _observers = new NativeArray<float2>(math.ceilpow2(total), Allocator.Persistent);
            }
            new NearChunksJob
            {
                Observers = _observers, Keys = _keys, Near = _near, Distance = distance, Count = count,
                ObserverCount = source.CollectObservers(_observers, _observers.Length),
            }.Run();
        }

        public void Dispose()
        {
            if (_observers.IsCreated) _observers.Dispose();
            if (_keys.IsCreated) _keys.Dispose();
            if (_near.IsCreated) _near.Dispose();
        }
    }

    [BurstCompile]
    public struct NearChunksJob : IJob
    {
        private const float ChunkUnits = MapGenerator.TerrainSide * MapGenerator.TerrainScale;

        [ReadOnly] public NativeArray<float2> Observers;
        [ReadOnly] public NativeArray<long>   Keys;
        public NativeArray<byte> Near;
        public float Distance;
        public int ObserverCount;
        public int Count;

        public void Execute()
        {
            float limit = Distance * Distance;
            for (int c = 0; c < Count; c++)
            {
                float2 min = new float2(Position2Int.GetX(Keys[c]), Position2Int.GetY(Keys[c])) * ChunkUnits;
                byte near = 0;
                for (int k = 0; k < ObserverCount; k++)
                {
                    float2 at = Observers[k];
                    if (math.distancesq(at, math.clamp(at, min, min + ChunkUnits)) > limit) continue;
                    near = 1;
                    break;
                }
                Near[c] = near;
            }
        }
    }
}
