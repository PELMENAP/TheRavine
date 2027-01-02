using System;
using TheRavine.Base;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace TheRavine.EntitySystem.Critters
{
    // The critters near the camera as instance matrices grouped by species. The candidates are gathered once per critter
    // tick, or when the camera has moved; a frame in between only interpolates them.
    public sealed class CritterInstances : IDisposable
    {
        // Candidates reach this far past the draw radius, so that a moving camera does not gather them every frame.
        private const float CameraSlack = 8f;

        private struct Candidate
        {
            public float2 From;
            public float2 To;
            public int2   Chunk;
            public int    Slot;
            public int    Group;
            public float  Size;
            public float  Heading;
        }

        [BurstCompile]
        private struct GatherJob : IJob
        {
            [ReadOnly] public CritterWorldView   World;
            [ReadOnly] public NativeArray<int2>  Prev;
            [ReadOnly] public NativeArray<int2>  Cell;
            [ReadOnly] public NativeArray<byte>  Species;
            [ReadOnly] public NativeArray<byte>  Heading;
            [ReadOnly] public NativeArray<float> Genome;
            [ReadOnly] public NativeArray<float> SpeciesScale;
            public NativeArray<Candidate>    Candidates;
            public NativeReference<int>      Found;
            public float2 Center;
            public float  Radius;
            public float  BaseSize;
            public int    Groups;
            public int    Count;

            public void Execute()
            {
                int found = 0;
                for (int i = 0; i < Count; i++)
                {
                    float2 from = CritterStore.CenterOf(Prev[i]);
                    float2 to = CritterStore.CenterOf(Cell[i]);
                    float reach = Radius + math.distance(from, to);
                    if (math.distancesq(to, Center) > reach * reach) continue;

                    int g = math.min((int)Species[i], Groups - 1);
                    float body = Genome[CritterStore.GenomeOffset(i) + CritterGenome.IdxSize];
                    Candidates[found++] = new Candidate
                    {
                        From = from,
                        To = to,
                        Chunk = Cell[i] >> CritterWorldView.ChunkShift,
                        Slot = World.TryLocateCell(Cell[i], out int slot, out _, out _) ? slot : -1,
                        Group = g,
                        Size = BaseSize * SpeciesScale[g] * math.sqrt(math.max(body, 0.05f)),
                        Heading = Heading[i] * CritterHeading.Angle,
                    };
                }
                Found.Value = found;
            }
        }

        [BurstCompile]
        private struct PlaceJob : IJob
        {
            [ReadOnly] public CritterWorldView       World;
            [ReadOnly] public NativeArray<float>     Heights;
            [ReadOnly] public NativeArray<Candidate> Candidates;
            public NativeArray<int>       Shown;
            public NativeArray<float3>    ShownPos;
            public NativeArray<int>       Counts;
            public NativeArray<int>       Offsets;
            public NativeArray<int>       Cursors;
            public NativeArray<float3>    GroupMin;
            public NativeArray<float3>    GroupMax;
            public NativeArray<Matrix4x4> Matrices;
            public NativeReference<int>   Total;
            public float2 Center;
            public float  RadiusSq;
            public float  Factor;
            public int    Groups;
            public int    CandidateCount;
            public int    MaxInstances;
            public InstanceCullParams Cull;

            public void Execute()
            {
                for (int g = 0; g < Groups; g++)
                {
                    Counts[g] = 0;
                    GroupMin[g] = new float3(float.PositiveInfinity);
                    GroupMax[g] = new float3(float.NegativeInfinity);
                }

                int total = 0;
                for (int k = 0; k < CandidateCount && total < MaxInstances; k++)
                {
                    Candidate c = Candidates[k];
                    float2 p = math.lerp(c.From, c.To, Factor);
                    if (math.distancesq(p, Center) > RadiusSq) continue;

                    float y = HeightAt(p, in c) + c.Size * 0.5f;
                    float3 pos = new(p.x, y, p.y);
                    float pad = c.Size * 1.5f;
                    float3 min = pos - pad;
                    float3 max = pos + pad;

                    if (Cull.UseFrustum != 0 &&
                        Cull.Frustum.TestAabb(min, max, Cull.FrustumMargin) == FrustumTestResult.Outside)
                        continue;

                    if (Cull.UseProjectedSize != 0)
                    {
                        float3 nearest = math.select(max, min, Cull.CameraForward >= 0f);
                        float depth = math.max(0f, math.dot(nearest - Cull.CameraPosition, Cull.CameraForward));
                        float pixels = ProjectedSizeMath.ProjectedPixels(c.Size, depth,
                            Cull.PixelsPerMeterAtUnit, Cull.IsOrthographic != 0, Cull.NearClip);
                        if (ProjectedSizeMath.ShouldCull(pixels, Cull.MinPixels, Cull.Hysteresis, false))
                            continue;
                    }

                    Counts[c.Group]++;
                    Shown[total] = k;
                    ShownPos[total] = pos;
                    total++;
                }

                int offset = 0;
                for (int g = 0; g < Groups; g++)
                {
                    Offsets[g] = offset;
                    Cursors[g] = offset;
                    offset += Counts[g];
                }

                for (int n = 0; n < total; n++)
                {
                    Candidate c = Candidates[Shown[n]];
                    float3 pos = ShownPos[n];
                    float pad = c.Size * 1.5f;
                    GroupMin[c.Group] = math.min(GroupMin[c.Group], pos - pad);
                    GroupMax[c.Group] = math.max(GroupMax[c.Group], pos + pad);
                    Matrices[Cursors[c.Group]++] = float4x4.TRS(pos,
                        quaternion.RotateY(-c.Heading), new float3(c.Size, c.Size, c.Size * 1.5f));
                }
                Total.Value = total;
            }

            private float HeightAt(float2 p, in Candidate c)
            {
                int2 cell = CritterStore.CellOf(p);
                int slot = c.Slot;
                if (math.any(cell >> CritterWorldView.ChunkShift != c.Chunk) && !World.TryLocateCell(cell, out slot, out _, out _)) return 0f;
                if (slot < 0) return 0f;
                int2 local = cell & (CritterWorldView.ChunkSize - 1);
                return Heights[slot * CritterWorldView.LandCells + (local.y << CritterWorldView.ChunkShift) + local.x];
            }
        }

        private NativeArray<Candidate> _candidates;
        private NativeArray<int>       _shown;
        private NativeArray<float3>    _shownPos;
        private NativeArray<int>       _counts;
        private NativeArray<int>       _offsets;
        private NativeArray<int>       _cursors;
        private NativeArray<float3>    _groupMin;
        private NativeArray<float3>    _groupMax;
        private NativeArray<float>     _scales;
        private NativeArray<Matrix4x4> _matrices;
        private NativeReference<int>   _result;
        private CritterSystem _gatheredFrom;
        private CritterLook   _gatheredLook;
        private int    _gatheredTick;
        private int    _gatheredCount;
        private float2 _gatheredAt;
        private int    _candidateCount;
        private bool   _disposed;

        // Grouped by species: group g holds CountOf(g) matrices from OffsetOf(g) on.
        public NativeArray<Matrix4x4> Matrices => _matrices;
        public int Total { get; private set; }
        public bool Built { get; private set; }

        public int CountOf(int group) => _counts.IsCreated && (uint)group < (uint)_counts.Length ? _counts[group] : 0;

        public int OffsetOf(int group) => _offsets[group];
        public int CandidateCount => _candidateCount;
        public int GatherRuns { get; private set; }

        public bool TryGetGroupBounds(int group, out float3 min, out float3 max)
        {
            if (!_groupMin.IsCreated || (uint)group >= (uint)_groupMin.Length || CountOf(group) <= 0)
            {
                min = float3.zero;
                max = float3.zero;
                return false;
            }
            min = _groupMin[group];
            max = _groupMax[group];
            return math.all(max >= min) && math.all(math.isfinite(min)) && math.all(math.isfinite(max));
        }

        public static float Factor(float now, float lastTick, float interval)
        {
            if (float.IsNaN(lastTick) || !(interval > 0f)) return 1f;
            return math.saturate((now - lastTick) / interval);
        }

        public static float2 Drawn(int2 prev, int2 cell, float f)
            => math.lerp(CritterStore.CenterOf(prev), CritterStore.CenterOf(cell), f);

        public void Rebuild(CritterSystem system, float cx, float cz, CritterLook look, float f = 1f)
            => Rebuild(system, cx, cz, look, f, default);

        public void Rebuild(CritterSystem system, float cx, float cz, CritterLook look, float f, in InstanceCullParams cull)
        {
            if (_disposed) return;
            var center = new float2(cx, cz);
            EnsureGroups(look);
            if (GatherDue(system, center, look)) Gather(system, center, look);

            int most = math.min(_candidateCount, look.MaxInstances);
            Ensure(ref _shown, most);
            Ensure(ref _shownPos, most);
            Ensure(ref _matrices, most);
            new PlaceJob
            {
                World = system.World.View, Heights = system.World.Heights, Candidates = _candidates, Shown = _shown, ShownPos = _shownPos,
                Counts = _counts, Offsets = _offsets, Cursors = _cursors, GroupMin = _groupMin, GroupMax = _groupMax, Matrices = _matrices, Total = _result,
                Center = center, RadiusSq = look.Radius * look.Radius, Factor = f, Groups = look.SpeciesCount,
                CandidateCount = _candidateCount, MaxInstances = look.MaxInstances, Cull = cull,
            }.Run();
            Total = _result.Value;
            Built = true;
        }

        // Between two ticks the store only loses rows, by a strike, so its count tells whether they moved.
        private bool GatherDue(CritterSystem system, float2 center, CritterLook look)
            => !ReferenceEquals(_gatheredFrom, system) || !ReferenceEquals(_gatheredLook, look)
            || _gatheredTick != system.TickCount || _gatheredCount != system.Store.Count
            || math.distancesq(_gatheredAt, center) > CameraSlack * CameraSlack;

        private void Gather(CritterSystem system, float2 center, CritterLook look)
        {
            var store = system.Store;
            int n = store.Count;
            Ensure(ref _candidates, n);
            new GatherJob
            {
                World = system.World.View, Prev = store.Prev, Cell = store.Cell, Species = store.Species, Heading = store.Heading,
                Genome = store.Genome, SpeciesScale = _scales, Candidates = _candidates, Found = _result,
                Center = center, Radius = look.Radius + CameraSlack, BaseSize = look.BaseSize, Groups = look.SpeciesCount, Count = n,
            }.Run();
            _candidateCount = _result.Value;
            _gatheredFrom = system;
            _gatheredLook = look;
            _gatheredTick = system.TickCount;
            _gatheredCount = n;
            _gatheredAt = center;
            GatherRuns++;
        }

        private void EnsureGroups(CritterLook look)
        {
            if (!_result.IsCreated) _result = new NativeReference<int>(Allocator.Persistent);
            if (ReferenceEquals(_gatheredLook, look)) return;

            int groups = look.SpeciesCount;
            Release(ref _counts);
            Release(ref _offsets);
            Release(ref _cursors);
            Release(ref _groupMin);
            Release(ref _groupMax);
            Release(ref _scales);
            _counts   = new NativeArray<int>(groups, Allocator.Persistent);
            _offsets  = new NativeArray<int>(groups, Allocator.Persistent);
            _cursors  = new NativeArray<int>(groups, Allocator.Persistent);
            _groupMin = new NativeArray<float3>(groups, Allocator.Persistent);
            _groupMax = new NativeArray<float3>(groups, Allocator.Persistent);
            _scales   = new NativeArray<float>(look.SpeciesScale, Allocator.Persistent);
        }

        private static void Ensure<T>(ref NativeArray<T> array, int needed) where T : struct
        {
            if (array.IsCreated && array.Length >= needed) return;
            Release(ref array);
            array = new NativeArray<T>(math.ceilpow2(math.max(needed, 64)), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        private static void Release<T>(ref NativeArray<T> array) where T : struct
        {
            if (array.IsCreated) array.Dispose();
            array = default;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Built = false;
            _gatheredFrom = null;
            _gatheredLook = null;
            Release(ref _candidates);
            Release(ref _shown);
            Release(ref _shownPos);
            Release(ref _counts);
            Release(ref _offsets);
            Release(ref _cursors);
            Release(ref _groupMin);
            Release(ref _groupMax);
            Release(ref _scales);
            Release(ref _matrices);
            if (_result.IsCreated) _result.Dispose();
        }
    }
}
