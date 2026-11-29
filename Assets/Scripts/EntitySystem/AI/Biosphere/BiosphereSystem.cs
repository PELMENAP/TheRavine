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
        private NativeArray<CellGene> _founder;
        private long[] _keys = new long[16];
        private int _count;
        private int _stamp;
        private bool _disposed;

        public int ChunkCount => _count;
        public ChemistryTable Table => _table;
        public int CellCount { get; private set; }
        public float EnergyStock { get; private set; }
        public float4 ElementMass { get; private set; }
        public int Divisions { get; private set; }
        public int Deaths { get; private set; }

        public BiosphereSystem(SimulationRules rules)
        {
            _table   = ChemistryTable.Build(rules);
            _handles = new NativeArray<JobHandle>(16, Allocator.Persistent);
            _founder = new NativeArray<CellGene>(CellProgram.GenomeSize, Allocator.Persistent);

            var genome = rules.BiosphereFounderGenome;
            for (int g = 0; g < math.min(genome.Length, CellProgram.GenomeSize); g++) _founder[g] = genome[g];

            if (_table.Rejected > 0)
                RavineLog.Warning($"[Biosphere] {_table.Rejected} reaction(s) rejected: unbalanced elements or bad substance index");
        }

        public void ResetCounters()
        {
            Divisions = 0;
            Deaths = 0;
        }

        public void Tick(float dt, ChunkFoodIndex index, EnergyLedger ledger, int maxFood)
        {
            if (_disposed || index == null || !(dt > 0f)) return;
            using var scope = TickMarker.Auto();

            ref readonly var p = ref SimulationRules.Frame.Biosphere;
            ChemistryView view = _table.View;

            SyncChunks(index, in p, in view);
            if (_count == 0)
            {
                CellCount = 0;
                EnergyStock = 0f;
                ElementMass = float4.zero;
                return;
            }

            if (_handles.Length < _count)
            {
                _handles.Dispose();
                _handles = new NativeArray<JobHandle>(math.ceilpow2(_count), Allocator.Persistent);
            }

            uint seed = (uint)RavineRandom.RangeInt(1, int.MaxValue);
            for (int i = 0; i < _count; i++)
            {
                ChunkBiosphere chunk = _active[i];
                index.TryGetSoil(chunk.Key, out _, out _, out float soil);
                _handles[i] = chunk.Schedule(in view, in p, _founder, dt, soil, seed + (uint)i * 2654435761u, default);
            }

            JobHandle.CombineDependencies(_handles.GetSubArray(0, _count)).Complete();

            Collect(index, ledger, maxFood, in p);
        }

        private void Collect(ChunkFoodIndex index, EnergyLedger ledger, int maxFood, in BiosphereParams p)
        {
            ref var flows = ref ledger.Flows;
            int cells = 0;
            float energy = 0f;
            float4 mass = float4.zero;

            for (int i = 0; i < _count; i++)
            {
                ChunkBiosphere chunk = _active[i];
                var sums = chunk.Sums;

                float soilDrawn = index.DrawSoil(chunk.Key, sums[CellTally.Soil]);
                flows.CellSoilIntake += soilDrawn;
                flows.SoilRelease    += soilDrawn;
                flows.CellYield      += sums[CellTally.Yield];
                flows.CellSeed       += sums[CellTally.Seed];
                flows.CellBasal      += sums[CellTally.Basal];
                flows.CellDivision   += sums[CellTally.Division];
                flows.CellFruitCost  += sums[CellTally.FruitCost];

                float death = sums[CellTally.Death];
                if (death > 0f)
                {
                    float2 at = ChunkFoodIndex.ChunkCenter(chunk.Key);
                    float stored = index.ReturnToSoil(at.x, at.y, death);
                    flows.SoilReturn += stored;
                    flows.CellDeath  += death - stored;
                }

                var fruit = chunk.Fruit;
                int fruits = chunk.FruitCount;
                for (int f = 0; f < fruits; f++)
                {
                    if (index.TryAddFruit(chunk.Key, fruit[f].Pos, p.FruitSearchCells, maxFood, out float nutrition))
                        flows.FoodSpawn += nutrition;
                }

                cells  += chunk.CellCount;
                energy += sums[CellTally.Energy];
                mass   += new float4(sums[CellTally.Mass], sums[CellTally.Mass + 1], sums[CellTally.Mass + 2], sums[CellTally.Mass + 3]);
                Divisions += chunk.Births;
                Deaths    += chunk.Deaths;
            }

            CellCount   = cells;
            EnergyStock = energy;
            ElementMass = mass;
        }

        private void SyncChunks(ChunkFoodIndex index, in BiosphereParams p, in ChemistryView view)
        {
            int n = index.CopyChunkKeys(ref _keys);
            _stamp++;

            for (int i = 0; i < n; i++)
            {
                long key = _keys[i];
                if (_byKey.TryGetValue(key, out ChunkBiosphere chunk))
                {
                    chunk.Stamp = _stamp;
                    continue;
                }

                chunk = new ChunkBiosphere(key, in p, in view);
                if (!index.FillLandMask(key, chunk.Land))
                {
                    chunk.Dispose();
                    continue;
                }

                SeedFounders(chunk, in p);
                chunk.Stamp = _stamp;
                _byKey[key] = chunk;
                if (_count == _active.Length) Array.Resize(ref _active, _count << 1);
                _active[_count++] = chunk;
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

        private static void SeedFounders(ChunkBiosphere chunk, in BiosphereParams p)
        {
            for (int f = 0; f < p.FoundersPerChunk; f++)
            {
                for (int attempt = 0; attempt < 8; attempt++)
                {
                    int pos = RavineRandom.RangeInt(0, CellTickJob.ChunkCells);
                    if (chunk.Land[pos] == 0) continue;
                    chunk.QueueSeed(pos, p.FounderEnergy);
                    break;
                }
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
            if (_founder.IsCreated) _founder.Dispose();
            _table.Dispose();
        }
    }
}
