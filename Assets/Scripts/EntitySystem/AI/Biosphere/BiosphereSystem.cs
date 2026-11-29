using System;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;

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
        private readonly float[] _weights = new float[CellProgram.MaxSpecies];
        private readonly float[] _energies = new float[CellProgram.MaxSpecies];
        private readonly int[] _speciesTotals = new int[CellProgram.MaxSpecies];
        private int _speciesCount;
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
        public int SpeciesAlive { get; private set; }
        public float DominantShare { get; private set; }
        public int SpeciesDefined => _speciesCount;
        public int Revision { get; private set; }
        public ChunkBiosphere[] Chunks => _active;
        public CellLook Look { get; }
        private BiosphereView _view;

        public int SpeciesCells(int species) => (uint)species < (uint)_speciesCount ? _speciesTotals[species] : 0;

        public BiosphereSystem(SimulationRules rules)
        {
            _table   = ChemistryTable.Build(rules);
            Look     = CellLook.Build(rules);
            _handles = new NativeArray<JobHandle>(16, Allocator.Persistent);

            var species = rules.BiosphereSpecies;
            _speciesCount = math.clamp(species.Length, 1, CellProgram.MaxSpecies);
            _founder = new NativeArray<CellGene>(_speciesCount * CellProgram.GenomeSize, Allocator.Persistent);
            for (int k = 0; k < _speciesCount; k++)
            {
                _weights[k] = species[k].weight;
                _energies[k] = species[k].founderEnergy;
                var genome = species[k].genome ?? System.Array.Empty<CellGene>();
                for (int g = 0; g < math.min(genome.Length, CellProgram.GenomeSize); g++)
                    _founder[k * CellProgram.GenomeSize + g] = genome[g];
            }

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
            UpdateView();
            if (_count == 0)
            {
                CellCount = 0;
                EnergyStock = 0f;
                ElementMass = float4.zero;
                SpeciesAlive = 0;
                DominantShare = 0f;
                System.Array.Clear(_speciesTotals, 0, _speciesTotals.Length);
                SpeciesAlive = 0;
                DominantShare = 0f;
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
            System.Array.Clear(_speciesTotals, 0, _speciesTotals.Length);

            for (int i = 0; i < _count; i++)
            {
                ChunkBiosphere chunk = _active[i];
                var sums = chunk.Sums;
                for (int k = 0; k < _speciesCount; k++) _speciesTotals[k] += chunk.SpeciesCells(k);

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

            int alive = 0, dominant = 0;
            for (int k = 0; k < _speciesCount; k++)
            {
                if (_speciesTotals[k] > 0) alive++;
                dominant = math.max(dominant, _speciesTotals[k]);
            }

            SpeciesAlive  = alive;
            DominantShare = cells > 0 ? (float)dominant / cells : 0f;
            Revision++;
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
                if (!index.FillLandMask(key, chunk.Land, chunk.Height))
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

        public static int PickSpecies(float[] weights, int count, float roll)
        {
            float total = 0f;
            for (int k = 0; k < count; k++) total += weights[k];
            if (!(total > 0f)) return 0;

            float at = math.saturate(roll) * total;
            for (int k = 0; k < count; k++)
            {
                at -= weights[k];
                if (at < 0f && weights[k] > 0f) return k;
            }
            for (int k = count - 1; k > 0; k--) if (weights[k] > 0f) return k;
            return 0;
        }

        private void SeedFounders(ChunkBiosphere chunk, in BiosphereParams p)
        {
            for (int f = 0; f < p.FoundersPerChunk; f++)
            {
                for (int attempt = 0; attempt < 8; attempt++)
                {
                    int pos = RavineRandom.RangeInt(0, CellTickJob.ChunkCells);
                    if (chunk.Land[pos] == 0) continue;
                    int species = PickSpecies(_weights, _speciesCount, RavineRandom.RangeFloat());
                    chunk.QueueSeed(pos, _energies[species], species);
                    break;
                }
            }
        }

        private void UpdateView()
        {
            var rules = SimulationRules.Active;
            bool wanted = rules.BiosphereViewEnabled && Application.isPlaying && !Application.isBatchMode;
            if (wanted && _view == null) _view = BiosphereView.Create(this, Look, rules.BiosphereViewPanel);
            else if (!wanted && _view != null) DestroyView();
        }

        private void DestroyView()
        {
            if (_view != null) UnityEngine.Object.Destroy(_view.gameObject);
            _view = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            DestroyView();
            for (int i = 0; i < _count; i++) _active[i].Dispose();
            _count = 0;
            _byKey.Clear();
            if (_handles.IsCreated) _handles.Dispose();
            if (_founder.IsCreated) _founder.Dispose();
            _table.Dispose();
        }
    }
}
