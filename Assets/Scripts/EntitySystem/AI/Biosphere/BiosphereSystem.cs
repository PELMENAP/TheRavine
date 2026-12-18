using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;

namespace TheRavine.EntitySystem.Biosphere
{
    public sealed class BiosphereSystem : IDisposable, ISeedSink, IGrazeSite
    {
        private static readonly ProfilerMarker TickMarker = new("BiosphereSystem.Tick");
        private static readonly ProfilerMarker SyncMarker = new("BiosphereSystem.Sync");
        private static readonly ProfilerMarker ReseedMarker = new("BiosphereSystem.Reseed");
        private static readonly ProfilerMarker ScheduleMarker = new("BiosphereSystem.Schedule");
        private static readonly ProfilerMarker WaitMarker = new("BiosphereSystem.Wait");
        private static readonly ProfilerMarker CollectMarker = new("BiosphereSystem.Collect");
        private static readonly ProfilerMarker ViewMarker = new("BiosphereSystem.View");

        private readonly ChemistryTable _table;
        private readonly LongDictionary<ChunkBiosphere> _byKey = new(16);
        private ChunkBiosphere[] _active = new ChunkBiosphere[16];
        private NativeArray<ChunkSlot> _slots;
        private JobHandle _handle;
        private bool _slotsDirty = true;
        private NativeArray<CellGene> _founder;
        private readonly float[] _weights = new float[CellProgram.MaxSpecies];
        private readonly float[] _energies = new float[CellProgram.MaxSpecies];
        private readonly float[] _effective = new float[CellProgram.MaxSpecies];
        private uint _killMask;
        private bool _forceReseed;
        private BiosphereTools _tools;
        private readonly int[] _speciesTotals = new int[CellProgram.MaxSpecies];
        private int _speciesCount;
        private long[] _keys = new long[16];
        private int _count;
        private int _stamp;
        private int _lastChunkSetVersion = -1;
        private ChunkFoodIndex _lastSyncIndex;
        private bool _disposed;
        private bool _pending;
        private bool _pendingComputeMass;
        private bool _massRequested;
        private bool _elementMassValid;
        private int _pendingCount;
        private int _pendingMaxFood;
        private int _pendingFruitSearchCells;
        private ChunkFoodIndex _pendingIndex;
        private EnergyLedger _pendingLedger;
        private ChunkFoodIndex _sinkIndex;

        // Seeds that bodies dropped since the last tick; they join the chunk queues before the next schedule, never while jobs run.
        private const int MaxDrops = 4096;
        private struct Drop { public long Key; public int Pos; public int Species; public float Energy; }
        private Drop[] _drops = new Drop[64];
        private CellGene[] _dropGenes = new CellGene[64 * CellProgram.GenomeSize];
        private int _dropCount;

        // Grazes the critters asked for since the last tick; they join the chunk queues before the next schedule. The results of the
        // tick that just closed wait in _grazeOut until the critter system takes them.
        private const int MaxGrazeAsks = 4096;
        private struct GrazeAsk { public long Key; public int Pos; public long Critter; }
        private GrazeAsk[] _grazeAsks = new GrazeAsk[64];
        private int _grazeAskCount;
        private GrazeResult[] _grazeOut = new GrazeResult[64];
        private int _grazeOutCount;
        private float _grazeTransit;

        // True: Tick schedules the chains and returns; the next Tick or CompletePending collects them. False: Tick collects at once.
        public bool Deferred { get; set; }
        // True: compute ChemistryMath.ElementMass on every tick. Leave false in steady state; SimulationLog calls RequestElementMass / SampleElementMass.
        public bool ComputeMass { get; set; }
        public bool IsPending => _pending;
        public void RequestElementMass() => _massRequested = true;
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
            _slots   = new NativeArray<ChunkSlot>(16, Allocator.Persistent);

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

        public unsafe void Tick(float dt, ChunkFoodIndex index, EnergyLedger ledger, int maxFood)
        {
            if (_disposed || index == null || !(dt > 0f)) return;
            CompletePending();
            using var scope = TickMarker.Auto();

            _sinkIndex = index;
            index.Seeds = this;
            index.Grazing = this;
            ref readonly var p = ref SimulationRules.Frame.Biosphere;
            ChemistryView view = _table.View;

            using (SyncMarker.Auto()) SyncChunks(index, in p, in view);
            using (ViewMarker.Auto()) UpdateView();
            FlushDrops(index, ledger);
            FlushGrazes();
            if (_count == 0)
            {
                CellCount = 0;
                EnergyStock = 0f;
                ElementMass = float4.zero;
                _elementMassValid = true;
                SpeciesAlive = 0;
                DominantShare = 0f;
                System.Array.Clear(_speciesTotals, 0, _speciesTotals.Length);
                return;
            }

            using (ReseedMarker.Auto()) Reseed(dt, in p);

            bool computeMass = ComputeMass || _massRequested;
            _massRequested = false;

            using (ScheduleMarker.Auto())
            {
                if (_slotsDirty) RebuildSlots();
                uint seed = (uint)RavineRandom.RangeInt(1, int.MaxValue);
                ChunkSlot* slots = (ChunkSlot*)_slots.GetUnsafePtr();
                for (int i = 0; i < _count; i++)
                {
                    ChunkBiosphere chunk = _active[i];
                    index.TryGetSoil(chunk.Key, out _, out _, out float soil);
                    chunk.WriteTick(ref UnsafeUtility.ArrayElementAsRef<ChunkSlot>(slots, i), soil, seed + (uint)i * 2654435761u, computeMass);
                }
                _handle = BiosphereStepJob.ScheduleAll(_slots, _count, in view, in p, _founder, dt, default);
            }

            _pending = true;
            _pendingComputeMass = computeMass;
            _pendingCount = _count;
            _pendingMaxFood = maxFood;
            _pendingFruitSearchCells = p.FruitSearchCells;
            _pendingIndex = index;
            _pendingLedger = ledger;
            if (!Deferred) CompletePending();
        }

        // Closes the tick that Tick scheduled: waits for the chains, then collects the flows into the ledger and the index.
        // Readers of the cell arrays outside the chain call it first; with nothing pending it does nothing.
        public void CompletePending()
        {
            if (!_pending) return;
            _pending = false;
            ChunkFoodIndex index = _pendingIndex;
            EnergyLedger ledger = _pendingLedger;
            _pendingIndex = null;
            _pendingLedger = null;

            using (WaitMarker.Auto()) _handle.Complete();
            _handle = default;
            ApplyFlips();
            using (CollectMarker.Auto()) Collect(index, ledger, _pendingMaxFood, _pendingFruitSearchCells, _pendingComputeMass);
        }

        // The job toggled each slot's flip; the fields follow it. _active is unchanged since Tick: SyncChunks runs only after CompletePending.
        private unsafe void ApplyFlips()
        {
            ChunkSlot* slots = (ChunkSlot*)_slots.GetUnsafeReadOnlyPtr();
            for (int i = 0; i < _pendingCount; i++) _active[i].Field.SetFlipped(slots[i].Flip != 0);
        }

        private unsafe void RebuildSlots()
        {
            _slotsDirty = false;
            if (_slots.Length < _count)
            {
                _slots.Dispose();
                _slots = new NativeArray<ChunkSlot>(math.ceilpow2(_count), Allocator.Persistent);
            }
            ChunkSlot* slots = (ChunkSlot*)_slots.GetUnsafePtr();
            for (int i = 0; i < _count; i++)
            {
                ref ChunkSlot slot = ref UnsafeUtility.ArrayElementAsRef<ChunkSlot>(slots, i);
                slot = default;
                _active[i].Bind(ref slot);
            }
        }

        private void Collect(ChunkFoodIndex index, EnergyLedger ledger, int maxFood, int fruitSearchCells, bool computeMass)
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
                    float stored = index.ReturnToSoilLocal(chunk.Key, chunk.DeathSoil);
                    flows.SoilReturn += stored;
                    flows.CellDeath  += death - stored;
                }

                // A swallowed seed the cell tick could not place is soil again; its energy left the carrier when it was swallowed.
                float rejected = sums[CellTally.Rejected];
                if (rejected > 0f)
                {
                    float2 at = ChunkFoodIndex.ChunkCenter(chunk.Key);
                    float stored = index.ReturnToSoil(at.x, at.y, rejected);
                    flows.SoilReturn += stored;
                    flows.GutRelease += stored;
                }

                CollectGrazes(chunk);

                var fruit = chunk.Fruit;
                int fruits = chunk.FruitCount;
                for (int f = 0; f < fruits; f++)
                {
                    if (index.TryAddFruit(chunk.Key, fruit[f].Pos, fruitSearchCells, maxFood, out float nutrition,
                            chunk.FruitGenes, f * CellProgram.GenomeSize, fruit[f].Species, true, fruit[f].Toxin))
                        flows.FoodSpawn += nutrition;
                }

                cells  += chunk.CellCount;
                energy += sums[CellTally.Energy];
                if (computeMass)
                    mass += new float4(sums[CellTally.Mass], sums[CellTally.Mass + 1], sums[CellTally.Mass + 2], sums[CellTally.Mass + 3]);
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
            ElementMass = computeMass ? mass : float4.zero;
            _elementMassValid = computeMass;
        }

        public float4 SampleElementMass()
        {
            if (_disposed) return float4.zero;
            CompletePending();
            if (_elementMassValid) return ElementMass;

            ChemistryView view = _table.View;
            int substances = view.Substances;
            float4 mass = float4.zero;
            for (int i = 0; i < _count; i++)
            {
                ChunkBiosphere chunk = _active[i];
                mass += chunk.Field.ElementMass(in view);
                var content = chunk.Content;
                int cellCount = chunk.CellCount;
                for (int c = 0; c < cellCount; c++)
                    mass += ChemistryMath.ElementMass(in view, content, c * substances);
            }
            ElementMass = mass;
            _elementMassValid = true;
            return mass;
        }

        private void SyncChunks(ChunkFoodIndex index, in BiosphereParams p, in ChemistryView view)
        {
            int version = index.ChunkSetVersion;
            if (ReferenceEquals(index, _lastSyncIndex) && version == _lastChunkSetVersion) return;

            int n = index.CopyChunkKeys(ref _keys);
            _stamp++;
            bool allReady = true;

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
                    allReady = false;
                    continue;
                }

                SeedFounders(chunk, in p);
                chunk.Stamp = _stamp;
                _byKey[key] = chunk;
                _slotsDirty = true;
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
                _slotsDirty = true;
            }

            _lastSyncIndex = index;
            _lastChunkSetVersion = allReady ? version : -1;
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

        private void Reseed(float dt, in BiosphereParams p)
        {
            bool force = _forceReseed;
            _forceReseed = false;
            uint kill = _killMask;
            _killMask = 0u;

            if (p.ReseedRate > 0f || force)
            {
                CellReseeder.EffectiveWeights(_weights, _speciesTotals, _speciesCount, p.ReseedRareBias, _effective);
                for (int i = 0; i < _count; i++)
                    CellReseeder.Reseed(_active[i], in p, dt, force, _effective, _energies, _speciesCount);
            }

            if (kill != 0u)
                for (int i = 0; i < _count; i++) _active[i].KillMask |= kill;
        }

        public int SeedAround(float wx, float wz, int species, int count, float radius, float energy)
        {
            if (_disposed || (uint)species >= (uint)_speciesCount) return 0;
            CompletePending();

            float e = energy > 0f ? energy : _energies[species];
            int queued = 0;
            for (int i = 0; i < count; i++)
            {
                float angle = RavineRandom.RangeFloat(0f, math.PI * 2f);
                float r = radius * math.sqrt(RavineRandom.RangeFloat());
                float x = wx + math.cos(angle) * r;
                float z = wz + math.sin(angle) * r;
                int cellX = (int)math.floor(x / TheRavine.Generator.MapGenerator.TerrainScale);
                int cellZ = (int)math.floor(z / TheRavine.Generator.MapGenerator.TerrainScale);
                long key = TheRavine.Extensions.Position2Int.Pack(cellX >> 6, cellZ >> 6);
                if (_byKey.TryGetValue(key, out ChunkBiosphere chunk) && chunk.TryQueueWorld(x, z, species, e)) queued++;
            }
            return queued;
        }

        public bool TryPlantSeed(float2 position, CellGene[] genes, int offset, int species, float energy)
        {
            if (_disposed || _dropCount >= MaxDrops || !(energy > 0f)) return false;

            int cellX = (int)math.floor(position.x / TheRavine.Generator.MapGenerator.TerrainScale);
            int cellZ = (int)math.floor(position.y / TheRavine.Generator.MapGenerator.TerrainScale);
            long key = TheRavine.Extensions.Position2Int.Pack(cellX >> 6, cellZ >> 6);
            if (!_byKey.TryGetValue(key, out ChunkBiosphere chunk)) return false;

            int pos = ((cellZ & 63) << 6) + (cellX & 63);
            if (chunk.Land[pos] == 0) return false;

            if (_dropCount == _drops.Length)
            {
                Array.Resize(ref _drops, _dropCount * 2);
                Array.Resize(ref _dropGenes, _dropCount * 2 * CellProgram.GenomeSize);
            }
            _drops[_dropCount] = new Drop { Key = key, Pos = pos, Species = species, Energy = energy };
            Array.Copy(genes, offset, _dropGenes, _dropCount * CellProgram.GenomeSize, CellProgram.GenomeSize);
            _dropCount++;
            return true;
        }

        // A drop the chunk cannot take any more (unloaded, queue full) goes to the soil where it fell: nothing is lost.
        private void FlushDrops(ChunkFoodIndex index, EnergyLedger ledger)
        {
            if (_dropCount == 0) return;
            ref var flows = ref ledger.Flows;
            for (int k = 0; k < _dropCount; k++)
            {
                Drop d = _drops[k];
                if (_byKey.TryGetValue(d.Key, out ChunkBiosphere chunk)
                    && chunk.QueueCarriedSeed(d.Pos, d.Energy, d.Species, _dropGenes, k * CellProgram.GenomeSize)) continue;

                float2 at = ChunkFoodIndex.ChunkCenter(d.Key);
                float stored = index.ReturnToSoil(at.x, at.y, d.Energy);
                flows.SoilReturn += stored;
                flows.GutRelease += stored;
            }
            _dropCount = 0;
        }

        public bool TryQueueGraze(float2 position, long critter)
        {
            if (_disposed || _grazeAskCount >= MaxGrazeAsks) return false;

            int cellX = (int)math.floor(position.x / TheRavine.Generator.MapGenerator.TerrainScale);
            int cellZ = (int)math.floor(position.y / TheRavine.Generator.MapGenerator.TerrainScale);
            long key = TheRavine.Extensions.Position2Int.Pack(cellX >> 6, cellZ >> 6);
            if (!_byKey.ContainsKey(key)) return false;

            if (_grazeAskCount == _grazeAsks.Length) Array.Resize(ref _grazeAsks, _grazeAskCount * 2);
            _grazeAsks[_grazeAskCount++] = new GrazeAsk { Key = key, Pos = ((cellZ & 63) << 6) + (cellX & 63), Critter = critter };
            return true;
        }

        public float GrazeInTransit => _grazeTransit;

        public int TakeGrazeResults(ref GrazeResult[] buffer)
        {
            int n = _grazeOutCount;
            if (n == 0) return 0;
            if (buffer == null || buffer.Length < n) buffer = new GrazeResult[math.ceilpow2(n)];
            Array.Copy(_grazeOut, buffer, n);
            _grazeOutCount = 0;
            _grazeTransit = 0f;
            return n;
        }

        // A request the chunk cannot take (unloaded, queue full) is answered empty at once, so the critter is free to ask again.
        private void FlushGrazes()
        {
            for (int k = 0; k < _grazeAskCount; k++)
            {
                GrazeAsk a = _grazeAsks[k];
                if (_byKey.TryGetValue(a.Key, out ChunkBiosphere chunk) && chunk.QueueGraze(a.Pos, a.Critter)) continue;
                AddGrazeResult(new GrazeResult { Critter = a.Critter, Pos = a.Pos, Position = CellCenter(a.Key, a.Pos) });
            }
            _grazeAskCount = 0;
        }

        private void CollectGrazes(ChunkBiosphere chunk)
        {
            int done = chunk.GrazeDone;
            for (int k = 0; k < done; k++)
            {
                GrazeResult r = chunk.GrazeResults[k];
                r.Position = CellCenter(chunk.Key, r.Pos);
                AddGrazeResult(r);
            }
            chunk.GrazeDone = 0;
        }

        private void AddGrazeResult(in GrazeResult r)
        {
            if (_grazeOutCount == _grazeOut.Length) Array.Resize(ref _grazeOut, _grazeOutCount * 2);
            _grazeOut[_grazeOutCount++] = r;
            _grazeTransit += r.Energy;
        }

        private static float2 CellCenter(long chunkKey, int pos)
        {
            const float scale = TheRavine.Generator.MapGenerator.TerrainScale;
            int x = (TheRavine.Extensions.Position2Int.GetX(chunkKey) << 6) + (pos & 63);
            int z = (TheRavine.Extensions.Position2Int.GetY(chunkKey) << 6) + (pos >> 6);
            return new float2((x + 0.5f) * scale, (z + 0.5f) * scale);
        }

        public void RequestKill(uint speciesMask) => _killMask |= speciesMask;

        public void RequestReseedNow() => _forceReseed = true;

        public string SpeciesName(int species) => (uint)species < (uint)_speciesCount ? Look.SpeciesName[species] : "?";

        private void UpdateView()
        {
            var rules = SimulationRules.Active;
            bool play = Application.isPlaying && !Application.isBatchMode;
            bool tools = play && (Application.isEditor || Debug.isDebugBuild);
            if (tools && _tools == null) _tools = BiosphereTools.Create(this);
            else if (!tools && _tools != null) DestroyTools();

            bool wanted = rules.BiosphereViewEnabled && Application.isPlaying && !Application.isBatchMode;
            if (wanted && _view == null) _view = BiosphereView.Create(this, Look, rules.BiosphereViewPanel);
            else if (!wanted && _view != null) DestroyView();
        }

        private void DestroyTools()
        {
            if (_tools != null) UnityEngine.Object.Destroy(_tools.gameObject);
            _tools = null;
        }

        private void DestroyView()
        {
            if (_view != null) UnityEngine.Object.Destroy(_view.gameObject);
            _view = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            CompletePending();
            _disposed = true;
            if (_sinkIndex != null && ReferenceEquals(_sinkIndex.Seeds, this)) _sinkIndex.Seeds = null;
            if (_sinkIndex != null && ReferenceEquals(_sinkIndex.Grazing, this)) _sinkIndex.Grazing = null;
            DestroyView();
            DestroyTools();
            for (int i = 0; i < _count; i++) _active[i].Dispose();
            _count = 0;
            _byKey.Clear();
            if (_slots.IsCreated) _slots.Dispose();
            if (_founder.IsCreated) _founder.Dispose();
            _table.Dispose();
        }
    }
}
