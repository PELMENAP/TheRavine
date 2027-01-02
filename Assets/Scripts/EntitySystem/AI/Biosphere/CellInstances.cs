using System;
using TheRavine.Base;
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
            [ReadOnly] public NativeArray<HierarchicalBounds> SpeciesBounds;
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
            public InstanceCullParams Cull;

            public NativeArray<int> Counts;
            public NativeArray<int> Offsets;
            public NativeArray<int> Cursors;
            public NativeArray<float4> Temp;
            public NativeArray<int> TempGroup;
            public NativeArray<float3> GroupMin;
            public NativeArray<float3> GroupMax;
            [WriteOnly] public NativeArray<float4> Instances;
            [WriteOnly] public NativeReference<int> Total;

            public void Execute()
            {
                for (int g = 0; g < Groups; g++)
                {
                    Counts[g] = 0;
                    GroupMin[g] = new float3(float.PositiveInfinity);
                    GroupMax[g] = new float3(float.NegativeInfinity);
                }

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
                        float size = CellSize * TypeScale[t]
                            * math.lerp(EnergyScaleMin, 1f, math.saturate(chunk.Energy[i] / EnergyMax));

                        float3 pos = new(x, chunk.Height[p] + size * 0.5f, z);
                        HierarchicalBounds local = SpeciesBounds[s];
                        float3 center = pos + local.Center * size;
                        float3 extents = local.Extents * math.abs(size);
                        float3 cMin = center - extents;
                        float3 cMax = center + extents;

                        if (Cull.UseFrustum != 0 &&
                            Cull.Frustum.TestAabb(cMin, cMax, Cull.FrustumMargin) == FrustumTestResult.Outside)
                            continue;

                        if (Cull.UseProjectedSize != 0)
                        {
                            float3 nearest = math.select(cMax, cMin, Cull.CameraForward >= 0f);
                            float depth = math.max(0f, math.dot(nearest - Cull.CameraPosition, Cull.CameraForward));
                            float pixels = ProjectedSizeMath.ProjectedPixels(math.abs(size), depth,
                                Cull.PixelsPerMeterAtUnit, Cull.IsOrthographic != 0, Cull.NearClip);
                            if (ProjectedSizeMath.ShouldCull(pixels, Cull.MinPixels, Cull.Hysteresis, false))
                                continue;
                        }

                        int g = s * TypeCount + t;
                        Temp[total] = new float4(pos.x, pos.y, pos.z, size);
                        TempGroup[total] = g;
                        GroupMin[g] = math.min(GroupMin[g], cMin);
                        GroupMax[g] = math.max(GroupMax[g], cMax);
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
        private NativeArray<HierarchicalBounds> _speciesBounds;
        private NativeArray<int> _counts;
        private NativeArray<int> _offsets;
        private NativeArray<int> _cursors;
        private NativeArray<float4> _temp;
        private NativeArray<int> _tempGroup;
        private NativeArray<float3> _groupMin;
        private NativeArray<float3> _groupMax;
        private NativeArray<float4> _instances;
        private NativeReference<int> _total;
        private bool _hasBuiltCull;
        private InstanceCullParams _builtCull;
        private int _builtHorizonRev = -1;
        private static readonly Unity.Profiling.ProfilerMarker CellBuildMarker = new("Spatial.CellBuild");
        private bool _disposed;

        // Compact float4 instances: xyz = world position, w = uniform scale; grouped contiguously by (species, type).
        public NativeArray<float4> Instances => _instances;
        public NativeArray<float3> GroupMin => _groupMin;
        public NativeArray<float3> GroupMax => _groupMax;
        public int[] Counts = Array.Empty<int>();
        public int[] Offsets = Array.Empty<int>();
        public int Total { get; private set; }
        public bool Built { get; private set; }
        public int CandidateChunks { get; private set; }
        public int VisibleChunks { get; private set; }

        public int CandidateCapacity => _chunks.IsCreated ? _chunks.Length : 0;

        public int CountOf(int group) => (uint)group < (uint)Counts.Length ? Counts[group] : 0;

        public float4 GetInstance(int group, int index) => _instances[Offsets[group] + index];

        public bool TryGetGroupBounds(int group, out float3 min, out float3 max)
        {
            if (!_groupMin.IsCreated || (uint)group >= (uint)Counts.Length || Counts[group] <= 0)
            {
                min = float3.zero;
                max = float3.zero;
                return false;
            }
            min = _groupMin[group];
            max = _groupMax[group];
            return math.all(max >= min) && math.all(math.isfinite(min)) && math.all(math.isfinite(max));
        }

        public static bool Intersects(in Frustum6 view, float2 corner, float2 heights, float padding)
        {
            if (!math.all(math.isfinite(heights))) return true;
            float3 low = new(corner.x, heights.x, corner.y);
            float3 high = new(corner.x + ChunkWorld, heights.y, corner.y + ChunkWorld);
            return view.TestAabb(low, high, padding) != FrustumTestResult.Outside;
        }

        public void Rebuild(LongDictionary<ChunkBiosphere> chunks, float cx, float cz, CellLook look)
            => Refresh(chunks, cx, cz, look, null, false, default, null);

        internal bool Refresh(LongDictionary<ChunkBiosphere> chunks, float cx, float cz, CellLook look,
            Frustum6? view, bool viewOnly)
            => Refresh(chunks, cx, cz, look, view, viewOnly, default, null);

        internal unsafe bool Refresh(LongDictionary<ChunkBiosphere> chunks, float cx, float cz, CellLook look,
            Frustum6? view, bool viewOnly, in InstanceCullParams cull, TerrainHorizonOcclusion horizon)
        {
            if (_disposed) return false;

            InstanceCullParams effCull = cull;
            if (effCull.UseFrustum == 0 && view.HasValue)
                effCull = new InstanceCullParams
                {
                    UseFrustum = 1,
                    UseProjectedSize = cull.UseProjectedSize,
                    IsOrthographic = cull.IsOrthographic,
                    Frustum = view.Value,
                    FrustumMargin = cull.FrustumMargin,
                    CameraPosition = cull.CameraPosition,
                    CameraForward = cull.CameraForward,
                    PixelsPerMeterAtUnit = cull.PixelsPerMeterAtUnit,
                    NearClip = cull.NearClip,
                    MinPixels = cull.MinPixels,
                    Hysteresis = cull.Hysteresis
                };
            bool hasCull = effCull.UseFrustum != 0 || effCull.UseProjectedSize != 0;
            bool hasHorizon = horizon != null && horizon.IsValid;
            int horizonRev = hasHorizon ? horizon.Revision : -1;

            int groups = look.Groups;
            int maxInstances = math.max(look.MaxInstances, 0);
            float radius = look.Radius;
            int minX = (int)math.floor((cx - radius) / ChunkWorld);
            int minZ = (int)math.floor((cz - radius) / ChunkWorld);
            int maxX = (int)math.floor((cx + radius) / ChunkWorld);
            int maxZ = (int)math.floor((cz + radius) / ChunkWorld);
            EnsureBuffers(groups, look.TypeCount, maxInstances, (maxX - minX + 1) * (maxZ - minZ + 1));

            float padding = 0f;
            if (effCull.UseFrustum != 0)
            {
                for (int t = 0; t < look.TypeCount; t++)
                    padding = math.max(padding, math.abs(look.TypeScale[t] * look.CellSize));
                padding = padding * 2f * math.max(1f, math.abs(look.EnergyScaleMin)) + effCull.FrustumMargin;
            }

            int candidateChunks = 0;
            int visible = 0;
            if (groups > 0 && maxInstances > 0 && chunks.Count != 0)
            {
                for (int z = minZ; z <= maxZ; z++)
                for (int x = minX; x <= maxX; x++)
                {
                    if (!chunks.TryGetValue(Position2Int.Pack(x, z), out var chunk) || chunk.CellCount == 0) continue;
                    candidateChunks++;
                    float2 corner = new float2(x, z) * ChunkWorld;
                    float2 delta = math.max(math.abs(new float2(cx, cz) - (corner + ChunkWorld * 0.5f)) - ChunkWorld * 0.5f, 0f);
                    if (math.lengthsq(delta) > radius * radius) continue;
                    if (effCull.UseFrustum != 0 && !Intersects(effCull.Frustum, corner, chunk.HeightRange, padding)) continue;
                    if (hasHorizon && math.all(math.isfinite(chunk.HeightRange)))
                    {
                        float3 chMin = new(corner.x - padding, chunk.HeightRange.x - padding, corner.y - padding);
                        float3 chMax = new(corner.x + ChunkWorld + padding, chunk.HeightRange.y + padding, corner.y + ChunkWorld + padding);
                        if (horizon.IsOccluded(chMin, chMax)) continue;
                    }

                    if (viewOnly && (visible >= VisibleChunks || _chunks[visible].BaseX != corner.x ||
                        _chunks[visible].BaseZ != corner.y)) viewOnly = false;
                    _chunks[visible++] = new ChunkView
                    {
                        Pos      = (int*)chunk.Pos.GetUnsafeReadOnlyPtr(),
                        Energy   = (float*)chunk.Energy.GetUnsafeReadOnlyPtr(),
                        Species  = (int*)chunk.Species.GetUnsafeReadOnlyPtr(),
                        Type     = (int*)chunk.Type.GetUnsafeReadOnlyPtr(),
                        Height   = (float*)chunk.Height.GetUnsafeReadOnlyPtr(),
                        Counters = (int*)chunk.Counters.GetUnsafeReadOnlyPtr(),
                        BaseX    = x * ChunkWorld,
                        BaseZ    = z * ChunkWorld
                    };
                }
            }

            CandidateChunks = candidateChunks;
            bool cullUnchanged = _hasBuiltCull == hasCull && (!hasCull || effCull.SameAs(in _builtCull));
            bool horizonUnchanged = _builtHorizonRev == horizonRev;
            if (viewOnly && Built && VisibleChunks == visible && (visible == 0 || (cullUnchanged && horizonUnchanged)))
                return false;
            using var profileCellBuild = CellBuildMarker.Auto();
            VisibleChunks = visible;
            _hasBuiltCull = hasCull;
            _builtCull = effCull;
            _builtHorizonRev = horizonRev;

            if (visible == 0)
            {
                Array.Clear(Counts, 0, Counts.Length);
                Array.Clear(Offsets, 0, Offsets.Length);
                Total = 0;
                Built = true;
                return true;
            }

            for (int t = 0; t < look.TypeCount; t++) _typeScale[t] = look.TypeScale[t];
            if (!_speciesBounds.IsCreated || _speciesBounds.Length < look.SpeciesCount)
            {
                DisposeNative(ref _speciesBounds);
                _speciesBounds = new NativeArray<HierarchicalBounds>(look.SpeciesCount, Allocator.Persistent);
            }
            for (int s = 0; s < look.SpeciesCount; s++)
                _speciesBounds[s] = CellRenderer.BoundsOf(look.SpeciesShape[s]);
            new RebuildJob
            {
                Chunks         = _chunks,
                ChunkCount     = visible,
                TypeScale      = _typeScale,
                SpeciesBounds  = _speciesBounds,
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
                Cull           = effCull,
                Counts         = _counts,
                Offsets        = _offsets,
                Cursors        = _cursors,
                Temp           = _temp,
                TempGroup      = _tempGroup,
                GroupMin       = _groupMin,
                GroupMax       = _groupMax,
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
            return true;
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
                DisposeNative(ref _groupMin);
                DisposeNative(ref _groupMax);
                _counts   = new NativeArray<int>(groupCap, Allocator.Persistent);
                _offsets  = new NativeArray<int>(groupCap, Allocator.Persistent);
                _cursors  = new NativeArray<int>(groupCap, Allocator.Persistent);
                _groupMin = new NativeArray<float3>(groupCap, Allocator.Persistent);
                _groupMax = new NativeArray<float3>(groupCap, Allocator.Persistent);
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
                DisposeNative(ref _chunks);
                _chunks = new NativeArray<ChunkView>(chunkCap, Allocator.Persistent);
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
            DisposeNative(ref _speciesBounds);
            DisposeNative(ref _counts);
            DisposeNative(ref _offsets);
            DisposeNative(ref _cursors);
            DisposeNative(ref _groupMin);
            DisposeNative(ref _groupMax);
            DisposeNative(ref _temp);
            DisposeNative(ref _tempGroup);
            DisposeNative(ref _instances);
            if (_total.IsCreated) _total.Dispose();
        }
    }
}
