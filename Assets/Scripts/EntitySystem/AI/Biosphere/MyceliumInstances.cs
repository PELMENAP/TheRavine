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
    public sealed class MyceliumInstances : IDisposable
    {
        private const float ChunkWorld = CellTickJob.ChunkSide * MapGenerator.TerrainScale;
        private const float GroundLift = 0.04f;
        // MyceliumWeb.shader defaults _WebSize to 3.2 (half-extent 1.6); 2.0 covers the patch conservatively.
        internal const float QuadHalfExtent = 2f;

        private unsafe struct ChunkView
        {
            [NativeDisableUnsafePtrRestriction] public int*   Pos;
            [NativeDisableUnsafePtrRestriction] public int*   Species;
            [NativeDisableUnsafePtrRestriction] public int*   Bond;
            [NativeDisableUnsafePtrRestriction] public short* Occupancy;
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
            [ReadOnly] public NativeArray<byte> SpeciesWeb;
            public int SpeciesCount;
            public float Cx;
            public float Cz;
            public float RadiusSq;
            public float DensityRef;
            public int MaxInstances;
            public InstanceCullParams Cull;

            public NativeArray<int> Counts;
            public NativeArray<int> Offsets;
            public NativeArray<int> Cursors;
            public NativeArray<float4> Temp;
            public NativeArray<int> TempSpecies;
            public NativeArray<float3> BoundsMin;
            public NativeArray<float3> BoundsMax;
            [WriteOnly] public NativeArray<float4> Instances;
            [WriteOnly] public NativeReference<int> Total;

            public void Execute()
            {
                for (int s = 0; s < SpeciesCount; s++)
                {
                    Counts[s] = 0;
                    BoundsMin[s] = new float3(float.PositiveInfinity);
                    BoundsMax[s] = new float3(float.NegativeInfinity);
                }

                int total = 0;
                int side = CellTickJob.ChunkSide;
                int sideMask = side - 1;
                int shift = CellTickJob.ChunkShift;
                float scale = MapGenerator.TerrainScale;
                float invRef = 1f / math.max(DensityRef, 0.05f);

                for (int c = 0; c < ChunkCount && total < MaxInstances; c++)
                {
                    ChunkView chunk = Chunks[c];
                    int count = chunk.Counters[CellTally.Count];
                    float bx = chunk.BaseX;
                    float bz = chunk.BaseZ;

                    for (int i = 0; i < count && total < MaxInstances; i++)
                    {
                        int s = chunk.Species[i];
                        if ((uint)s >= (uint)SpeciesCount || SpeciesWeb[s] == 0) continue;

                        int bond = chunk.Bond[i];
                        if (bond == 0) continue;

                        int p = chunk.Pos[i];
                        int lx = p & sideMask;
                        int lz = p >> shift;
                        float x = bx + (lx + 0.5f) * scale;
                        float z = bz + (lz + 0.5f) * scale;
                        float dx = x - Cx;
                        float dz = z - Cz;
                        if (dx * dx + dz * dz > RadiusSq) continue;

                        int bonds = 0;
                        int z0 = math.max(lz - 1, 0);
                        int z1 = math.min(lz + 1, side - 1);
                        int x0 = math.max(lx - 1, 0);
                        int x1 = math.min(lx + 1, side - 1);
                        for (int nz = z0; nz <= z1; nz++)
                        {
                            int row = nz << shift;
                            for (int nx = x0; nx <= x1; nx++)
                            {
                                if (nx == lx && nz == lz) continue;
                                int nb = chunk.Occupancy[row + nx] - 1;
                                if (nb >= 0 && CellBond.Between(bond, chunk.Bond[nb]) > 0f) bonds++;
                            }
                        }
                        if (bonds == 0) continue;

                        float density = math.saturate((bonds * 0.125f) * invRef);
                        float3 pos = new(x, chunk.Height[p] + GroundLift, z);
                        if (Cull.UseFrustum != 0)
                        {
                            float3 qExt = new(QuadHalfExtent, 0.25f, QuadHalfExtent);
                            if (Cull.Frustum.TestAabb(pos - qExt, pos + qExt, Cull.FrustumMargin) == FrustumTestResult.Outside)
                                continue;
                        }
                        Temp[total] = new float4(pos.x, pos.y, pos.z, density);
                        TempSpecies[total] = s;
                        BoundsMin[s] = math.min(BoundsMin[s], pos);
                        BoundsMax[s] = math.max(BoundsMax[s], pos);
                        Counts[s]++;
                        total++;
                    }
                }

                int offset = 0;
                for (int s = 0; s < SpeciesCount; s++)
                {
                    Offsets[s] = offset;
                    Cursors[s] = offset;
                    offset += Counts[s];
                }

                for (int k = 0; k < total; k++)
                {
                    int s = TempSpecies[k];
                    Instances[Cursors[s]++] = Temp[k];
                }

                Total.Value = total;
            }
        }

        private NativeArray<ChunkView> _chunks;
        private NativeArray<byte> _speciesWeb;
        private NativeArray<int> _counts;
        private NativeArray<int> _offsets;
        private NativeArray<int> _cursors;
        private NativeArray<float4> _temp;
        private NativeArray<int> _tempSpecies;
        private NativeArray<float3> _boundsMin;
        private NativeArray<float3> _boundsMax;
        private NativeArray<float4> _instances;
        private NativeReference<int> _total;
        private bool _hasBuiltCull;
        private InstanceCullParams _builtCull;
        private int _builtHorizonRev = -1;
        private bool _disposed;

        // Compact float4 instances: xyz = world ground position, w = normalized bonded density [0..1].
        public NativeArray<float4> Instances => _instances;
        public int[] Counts = Array.Empty<int>();
        public int[] Offsets = Array.Empty<int>();
        public int Total { get; private set; }
        public bool Built { get; private set; }
        internal bool HasInstances => Built && Total > 0;
        public int VisibleChunks { get; private set; }

        public int CountOf(int species) => (uint)species < (uint)Counts.Length ? Counts[species] : 0;

        public bool TryGetSpeciesBounds(int species, out float3 min, out float3 max)
        {
            if (!_boundsMin.IsCreated || (uint)species >= (uint)Counts.Length || Counts[species] <= 0)
            {
                min = float3.zero;
                max = float3.zero;
                return false;
            }
            min = _boundsMin[species];
            max = _boundsMax[species];
            return math.all(max >= min) && math.all(math.isfinite(min)) && math.all(math.isfinite(max));
        }

        public void Rebuild(LongDictionary<ChunkBiosphere> chunks, float cx, float cz, CellLook look)
            => Refresh(chunks, cx, cz, look, null, false, default, null);

        internal bool Refresh(LongDictionary<ChunkBiosphere> chunks, float cx, float cz, CellLook look,
            Frustum6? view, bool viewOnly = false)
            => Refresh(chunks, cx, cz, look, view, viewOnly, default, null);

        internal unsafe bool Refresh(LongDictionary<ChunkBiosphere> chunks, float cx, float cz, CellLook look,
            Frustum6? view, bool viewOnly, in InstanceCullParams cull, TerrainHorizonOcclusion horizon)
        {
            if (_disposed) return false;

            InstanceCullParams effCull = cull;
            if (effCull.UseFrustum == 0 && view.HasValue)
                effCull = InstanceCullParams.FromFrustum(view.Value, cull.FrustumMargin);
            bool hasCull = effCull.UseFrustum != 0 || effCull.UseProjectedSize != 0;
            bool hasHorizon = horizon != null && horizon.IsValid;
            int horizonRev = hasHorizon ? horizon.Revision : -1;

            int speciesCount = look.SpeciesCount;
            bool anyWeb = false;
            if (look.SpeciesWeb != null)
                for (int s = 0; s < speciesCount; s++)
                    if (look.SpeciesWeb[s]) { anyWeb = true; break; }

            if (!anyWeb || look.Radius <= 0f || look.MaxInstances <= 0 || chunks.Count == 0)
            {
                if (Counts.Length != speciesCount)
                {
                    Array.Resize(ref Counts, speciesCount);
                    Array.Resize(ref Offsets, speciesCount);
                }
                Array.Clear(Counts, 0, Counts.Length);
                Array.Clear(Offsets, 0, Offsets.Length);
                Total = 0;
                VisibleChunks = 0;
                _hasBuiltCull = hasCull;
                _builtCull = effCull;
                _builtHorizonRev = horizonRev;
                Built = true;
                return false;
            }

            float radius = look.Radius;
            int minX = (int)math.floor((cx - radius) / ChunkWorld);
            int minZ = (int)math.floor((cz - radius) / ChunkWorld);
            int maxX = (int)math.floor((cx + radius) / ChunkWorld);
            int maxZ = (int)math.floor((cz + radius) / ChunkWorld);
            int maxInstances = math.max(look.MaxInstances, 1);
            EnsureBuffers(speciesCount, maxInstances, (maxX - minX + 1) * (maxZ - minZ + 1));

            for (int s = 0; s < speciesCount; s++) _speciesWeb[s] = (byte)(look.SpeciesWeb[s] ? 1 : 0);

            float padding = QuadHalfExtent + effCull.FrustumMargin;
            int visible = 0;
            for (int z = minZ; z <= maxZ; z++)
            for (int x = minX; x <= maxX; x++)
            {
                if (!chunks.TryGetValue(Position2Int.Pack(x, z), out var chunk) || chunk.CellCount == 0) continue;
                float2 corner = new float2(x, z) * ChunkWorld;
                float2 delta = math.max(math.abs(new float2(cx, cz) - (corner + ChunkWorld * 0.5f)) - ChunkWorld * 0.5f, 0f);
                if (math.lengthsq(delta) > radius * radius) continue;
                if (effCull.UseFrustum != 0 && !CellInstances.Intersects(effCull.Frustum, corner, chunk.HeightRange, padding)) continue;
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
                    Pos       = (int*)chunk.Pos.GetUnsafeReadOnlyPtr(),
                    Species   = (int*)chunk.Species.GetUnsafeReadOnlyPtr(),
                    Bond      = (int*)chunk.Bond.GetUnsafeReadOnlyPtr(),
                    Occupancy = (short*)chunk.Occupancy.GetUnsafeReadOnlyPtr(),
                    Height    = (float*)chunk.Height.GetUnsafeReadOnlyPtr(),
                    Counters  = (int*)chunk.Counters.GetUnsafeReadOnlyPtr(),
                    BaseX     = corner.x,
                    BaseZ     = corner.y
                };
            }

            bool cullUnchanged = _hasBuiltCull == hasCull && (!hasCull || effCull.SameAs(in _builtCull));
            bool horizonUnchanged = _builtHorizonRev == horizonRev;
            if (viewOnly && Built && VisibleChunks == visible && (visible == 0 || (cullUnchanged && horizonUnchanged)))
                return false;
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

            new RebuildJob
            {
                Chunks       = _chunks,
                ChunkCount   = visible,
                SpeciesWeb   = _speciesWeb,
                SpeciesCount = speciesCount,
                Cx           = cx,
                Cz           = cz,
                RadiusSq     = radius * radius,
                DensityRef   = look.WebDensityRef,
                MaxInstances = maxInstances,
                Cull         = effCull,
                Counts       = _counts,
                Offsets      = _offsets,
                Cursors      = _cursors,
                Temp         = _temp,
                TempSpecies  = _tempSpecies,
                BoundsMin    = _boundsMin,
                BoundsMax    = _boundsMax,
                Instances    = _instances,
                Total        = _total
            }.Run();

            for (int s = 0; s < speciesCount; s++)
            {
                Counts[s] = _counts[s];
                Offsets[s] = _offsets[s];
            }
            Total = _total.Value;
            Built = true;
            return true;
        }

        private void EnsureBuffers(int speciesCount, int maxInstances, int chunkCount)
        {
            if (Counts.Length != speciesCount)
            {
                Array.Resize(ref Counts, speciesCount);
                Array.Resize(ref Offsets, speciesCount);
            }

            int spCap = math.max(speciesCount, 1);
            if (!_speciesWeb.IsCreated || _speciesWeb.Length < spCap)
            {
                DisposeNative(ref _speciesWeb);
                DisposeNative(ref _counts);
                DisposeNative(ref _offsets);
                DisposeNative(ref _cursors);
                DisposeNative(ref _boundsMin);
                DisposeNative(ref _boundsMax);
                _speciesWeb = new NativeArray<byte>(spCap, Allocator.Persistent);
                _counts     = new NativeArray<int>(spCap, Allocator.Persistent);
                _offsets    = new NativeArray<int>(spCap, Allocator.Persistent);
                _cursors    = new NativeArray<int>(spCap, Allocator.Persistent);
                _boundsMin  = new NativeArray<float3>(spCap, Allocator.Persistent);
                _boundsMax  = new NativeArray<float3>(spCap, Allocator.Persistent);
            }

            int instCap = math.max(maxInstances, 1);
            if (!_instances.IsCreated || _instances.Length < instCap)
            {
                int grown = math.ceilpow2(instCap);
                DisposeNative(ref _instances);
                DisposeNative(ref _temp);
                DisposeNative(ref _tempSpecies);
                _instances   = new NativeArray<float4>(grown, Allocator.Persistent);
                _temp        = new NativeArray<float4>(grown, Allocator.Persistent);
                _tempSpecies = new NativeArray<int>(grown, Allocator.Persistent);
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
            DisposeNative(ref _speciesWeb);
            DisposeNative(ref _counts);
            DisposeNative(ref _offsets);
            DisposeNative(ref _cursors);
            DisposeNative(ref _boundsMin);
            DisposeNative(ref _boundsMax);
            DisposeNative(ref _temp);
            DisposeNative(ref _tempSpecies);
            DisposeNative(ref _instances);
            if (_total.IsCreated) _total.Dispose();
        }
    }
}
