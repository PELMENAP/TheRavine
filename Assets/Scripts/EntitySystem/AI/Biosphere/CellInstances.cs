using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using TheRavine.Extensions;
using TheRavine.Generator;

namespace TheRavine.EntitySystem.Biosphere
{
    public sealed class CellInstances : IDisposable
    {
        private const float ChunkWorld = CellTickJob.ChunkSide * MapGenerator.TerrainScale;

        private unsafe struct ChunkView
        {
            [NativeDisableUnsafePtrRestriction] public int*   Pos;
            [NativeDisableUnsafePtrRestriction] public float* Energy;
            [NativeDisableUnsafePtrRestriction] public int*   Species;
            [NativeDisableUnsafePtrRestriction] public int*   Type;
            [NativeDisableUnsafePtrRestriction] public float* Height;
            [NativeDisableUnsafePtrRestriction] public int*   Counters;
            public float BaseX;
            public float BaseZ;
        }

        [BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
        private unsafe struct RebuildJob : IJob
        {
            [ReadOnly] public NativeArray<ChunkView> Chunks;
            public int ChunkCount;
            [ReadOnly] public NativeArray<float> TypeScale;
            public float Cx;
            public float Cz;
            public float RadiusSq;
            public int MaxInstances;
            public int SpeciesCount;
            public int TypeCount;
            public int Groups;
            public float CellSize;
            public float EnergyScaleMin;
            public float EnergyMax;

            public NativeArray<int> Counts;
            public NativeArray<int> Offsets;
            public NativeArray<int> Cursors;
            public NativeArray<float4> Temp;
            public NativeArray<int> TempGroup;
            [WriteOnly] public NativeArray<float4> Instances;
            [WriteOnly] public NativeReference<int> Total;

            public void Execute()
            {
                for (int g = 0; g < Groups; g++) Counts[g] = 0;

                int total = 0;
                int max = MaxInstances;
                int sideMask = CellTickJob.ChunkSide - 1;
                int shift = CellTickJob.ChunkShift;
                float scale = MapGenerator.TerrainScale;

                for (int c = 0; c < ChunkCount && total < max; c++)
                {
                    ChunkView chunk = Chunks[c];
                    int count = chunk.Counters[CellTally.Count];
                    float bx = chunk.BaseX;
                    float bz = chunk.BaseZ;

                    for (int i = 0; i < count && total < max; i++)
                    {
                        int p = chunk.Pos[i];
                        float x = bx + ((p & sideMask) + 0.5f) * scale;
                        float z = bz + ((p >> shift) + 0.5f) * scale;
                        float dx = x - Cx;
                        float dz = z - Cz;
                        if (dx * dx + dz * dz > RadiusSq) continue;

                        int s = math.clamp(chunk.Species[i], 0, SpeciesCount - 1);
                        int t = math.clamp(chunk.Type[i], 0, TypeCount - 1);
                        int g = s * TypeCount + t;
                        float size = CellSize * TypeScale[t]
                            * math.lerp(EnergyScaleMin, 1f, math.saturate(chunk.Energy[i] / EnergyMax));

                        Temp[total] = new float4(x, chunk.Height[p] + size * 0.5f, z, size);
                        TempGroup[total] = g;
                        Counts[g]++;
                        total++;
                    }
                }

                int offset = 0;
                for (int g = 0; g < Groups; g++)
                {
                    Offsets[g] = offset;
                    Cursors[g] = offset;
                    offset += Counts[g];
                }

                for (int k = 0; k < total; k++)
                {
                    int g = TempGroup[k];
                    int dst = Cursors[g]++;
                    Instances[dst] = Temp[k];
                }

                Total.Value = total;
            }
        }

        private NativeArray<ChunkView> _chunks;
        private NativeArray<float> _typeScale;
        private NativeArray<int> _counts;
        private NativeArray<int> _offsets;
        private NativeArray<int> _cursors;
        private NativeArray<float4> _temp;
        private NativeArray<int> _tempGroup;
        private NativeArray<float4> _instances;
        private NativeReference<int> _total;
        private bool _disposed;

        // Compact float4 instances (xyz = world position, w = uniform scale), grouped contiguously by (species, type).
        public NativeArray<float4> Instances => _instances;
        public int[] Counts = Array.Empty<int>();
        public int[] Offsets = Array.Empty<int>();
        public int Total { get; private set; }
        // False until the first Rebuild: the buffers are empty and nothing may be drawn.
        public bool Built { get; private set; }

        public int CountOf(int group) => (uint)group < (uint)Counts.Length ? Counts[group] : 0;

        public float4 GetInstance(int group, int index) => _instances[Offsets[group] + index];

        public unsafe void Rebuild(ChunkBiosphere[] chunks, int chunkCount, float cx, float cz, CellLook look)
        {
            if (_disposed) return;

            int groups = look.Groups;
            int maxInstances = math.max(look.MaxInstances, 0);
            EnsureBuffers(groups, look.TypeCount, maxInstances, chunkCount);

            for (int t = 0; t < look.TypeCount; t++) _typeScale[t] = look.TypeScale[t];

            if (groups == 0 || maxInstances == 0 || chunkCount == 0)
            {
                Array.Clear(Counts, 0, Counts.Length);
                Array.Clear(Offsets, 0, Offsets.Length);
                Total = 0;
                Built = true;
                return;
            }

            float radius = look.Radius;
            float reach = radius + ChunkWorld * 0.75f;
            float reachSq = reach * reach;
            int visible = 0;

            for (int c = 0; c < chunkCount; c++)
            {
                ChunkBiosphere chunk = chunks[c];
                float bx = Position2Int.GetX(chunk.Key) * ChunkWorld;
                float bz = Position2Int.GetY(chunk.Key) * ChunkWorld;
                float mx = bx + ChunkWorld * 0.5f - cx;
                float mz = bz + ChunkWorld * 0.5f - cz;
                if (mx * mx + mz * mz > reachSq) continue;

                _chunks[visible++] = new ChunkView
                {
                    Pos      = (int*)chunk.Pos.GetUnsafeReadOnlyPtr(),
                    Energy   = (float*)chunk.Energy.GetUnsafeReadOnlyPtr(),
                    Species  = (int*)chunk.Species.GetUnsafeReadOnlyPtr(),
                    Type     = (int*)chunk.Type.GetUnsafeReadOnlyPtr(),
                    Height   = (float*)chunk.Height.GetUnsafeReadOnlyPtr(),
                    Counters = (int*)chunk.Counters.GetUnsafeReadOnlyPtr(),
                    BaseX    = bx,
                    BaseZ    = bz
                };
            }

            if (visible == 0)
            {
                Array.Clear(Counts, 0, Counts.Length);
                Array.Clear(Offsets, 0, Offsets.Length);
                Total = 0;
                Built = true;
                return;
            }

            new RebuildJob
            {
                Chunks         = _chunks,
                ChunkCount     = visible,
                TypeScale      = _typeScale,
                Cx             = cx,
                Cz             = cz,
                RadiusSq       = radius * radius,
                MaxInstances   = maxInstances,
                SpeciesCount   = look.SpeciesCount,
                TypeCount      = look.TypeCount,
                Groups         = groups,
                CellSize       = look.CellSize,
                EnergyScaleMin = look.EnergyScaleMin,
                EnergyMax      = look.EnergyMax,
                Counts         = _counts,
                Offsets        = _offsets,
                Cursors        = _cursors,
                Temp           = _temp,
                TempGroup      = _tempGroup,
                Instances      = _instances,
                Total          = _total
            }.Run();

            for (int g = 0; g < groups; g++)
            {
                Counts[g] = _counts[g];
                Offsets[g] = _offsets[g];
            }
            Total = _total.Value;
            Built = true;
        }

        private void EnsureBuffers(int groups, int typeCount, int maxInstances, int chunkCount)
        {
            if (Counts.Length != groups)
            {
                Array.Resize(ref Counts, groups);
                Array.Resize(ref Offsets, groups);
            }

            int groupCap = math.max(groups, 1);
            if (!_counts.IsCreated || _counts.Length < groupCap)
            {
                DisposeNative(ref _counts);
                DisposeNative(ref _offsets);
                DisposeNative(ref _cursors);
                _counts  = new NativeArray<int>(groupCap, Allocator.Persistent);
                _offsets = new NativeArray<int>(groupCap, Allocator.Persistent);
                _cursors = new NativeArray<int>(groupCap, Allocator.Persistent);
            }

            int typeCap = math.max(typeCount, 1);
            if (!_typeScale.IsCreated || _typeScale.Length < typeCap)
            {
                DisposeNative(ref _typeScale);
                _typeScale = new NativeArray<float>(typeCap, Allocator.Persistent);
            }

            int instanceCap = math.max(maxInstances, 1);
            if (!_instances.IsCreated || _instances.Length < instanceCap)
            {
                int grown = math.ceilpow2(instanceCap);
                DisposeNative(ref _instances);
                DisposeNative(ref _temp);
                DisposeNative(ref _tempGroup);
                _instances = new NativeArray<float4>(grown, Allocator.Persistent);
                _temp      = new NativeArray<float4>(grown, Allocator.Persistent);
                _tempGroup = new NativeArray<int>(grown, Allocator.Persistent);
            }

            int chunkCap = math.max(chunkCount, 1);
            if (!_chunks.IsCreated || _chunks.Length < chunkCap)
            {
                int grown = math.ceilpow2(chunkCap);
                DisposeNative(ref _chunks);
                _chunks = new NativeArray<ChunkView>(grown, Allocator.Persistent);
            }

            if (!_total.IsCreated) _total = new NativeReference<int>(0, Allocator.Persistent);
        }

        private static void DisposeNative<T>(ref NativeArray<T> array) where T : struct
        {
            if (array.IsCreated) array.Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            DisposeNative(ref _chunks);
            DisposeNative(ref _typeScale);
            DisposeNative(ref _counts);
            DisposeNative(ref _offsets);
            DisposeNative(ref _cursors);
            DisposeNative(ref _temp);
            DisposeNative(ref _tempGroup);
            DisposeNative(ref _instances);
            if (_total.IsCreated) _total.Dispose();
        }
    }
}
