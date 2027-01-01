using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.EntitySystem.Critters;

namespace TheRavine.EntitySystem.Biosphere
{
    public sealed class BiosphereSystem : IDisposable, ISeedSink, IGrazeSite
    {
        private readonly ChemistryTable _table;
        private readonly LongDictionary<ChunkBiosphere> _byKey = new(16);
        private ChunkBiosphere[] _active = new ChunkBiosphere[16];
        private NativeArray<ChunkSlot> _slots;
        private JobHandle _handle;
        private bool _slotsDirty = true;
        private readonly NearChunks _near = new();
        private uint _turns;
        private uint _ticks;
        private NativeArray<CellGene> _founder;
        private readonly CellPrograms _programs = new();
        private readonly float[] _weights = new float[CellProgram.MaxSpecies];
        private readonly float[] _energies = new float[CellProgram.MaxSpecies];
        private readonly float[] _effective = new float[CellProgram.MaxSpecies];
        private readonly ObjectInfo[] _fruitingBodies = new ObjectInfo[CellProgram.MaxSpecies];
        private uint _killMask;
        private bool _forceReseed;
        private BiosphereTools _tools;
        private readonly int[] _speciesTotals = new int[CellProgram.MaxSpecies];
        private int _speciesCount;
        private long[] _keys = new long[16];
        private readonly System.Collections.Generic.Dictionary<long, ChunkBiosphere> _sleeping = new();
        private readonly System.Collections.Generic.Dictionary<long, byte[]> _archived = new();
        private long _archivedBytes;

        internal void RestoreChunks(System.Collections.Generic.Dictionary<long, byte[]> chunks)
        {
            if (chunks == null) return;
            foreach (var entry in chunks)
            {
                _founded.Add(entry.Key);
                _archived.Add(entry.Key, entry.Value);
                _archivedBytes += entry.Value.Length + 12L;
            }
        }

        internal System.Collections.Generic.Dictionary<long, byte[]> CaptureChunks()
        {
            CompletePending();
            var chunks = new System.Collections.Generic.Dictionary<long, byte[]>(_archived);
            foreach (var entry in _sleeping) chunks.Add(entry.Key, entry.Value.CaptureCells());
            for (int i = 0; i < _count; i++) chunks.Add(_active[i].Key, _active[i].CaptureCells());
            foreach (long key in _founded) chunks.TryAdd(key, Array.Empty<byte>());
            return chunks;
        }

        private readonly System.Collections.Generic.HashSet<long> _founded = new();
        public int StreamOverflows { get; private set; }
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

        // Seeds dropped since the last tick join the chunk queues before the next schedule, never while jobs run.
        private const int MaxDrops = 4096;
        private struct Drop { public uint Lineage; public int Generation; public long Key; public int Pos; public int Species; public float Energy; public bool Emigrant; public long Home; }
        private Drop[] _drops = new Drop[64];
        private CellGene[] _dropGenes = new CellGene[64 * CellProgram.GenomeSize];
        private int _dropCount;

        private const int MaxGrazeAsks = 4096;
        private struct GrazeAsk { public long Key; public int Pos; public long Critter; }
        private GrazeAsk[] _grazeAsks = new GrazeAsk[64];
        private int _grazeAskCount;
        private ICellGrazeReceiver[] _agentGrazeQueue = new ICellGrazeReceiver[16];
        private int _agentGrazeQueueCount;
        private ICellGrazeReceiver[] _agentGrazePending = new ICellGrazeReceiver[16];
        private int _agentGrazePendingCount;
        private GrazeResult[] _grazeOut = new GrazeResult[64];
        private int _grazeOutCount;
        private float _grazeTransit;

        // True: Tick schedules the chains and returns; the next Tick or CompletePending collects them.
        // False: Tick collects at once.
        public bool Deferred { get; set; }
        // Without a source every chunk steps every tick.
        public ICritterObserverSource Observers { get; set; }
        public bool ComputeMass { get; set; }
        public bool IsPending => _pending;
        public void RequestElementMass() => _massRequested = true;
        public int ChunkCount => _count;
        public ChemistryTable Table => _table;
        public int CellCount { get; private set; }
        public float DetritusStock { get; private set; }
        public int Submitted => _view == null ? -1 : _view.Submitted;
        public float EnergyStock { get; private set; }
        public float4 ElementMass { get; private set; }
        public int Divisions { get; private set; }
        public int Deaths { get; private set; }
        // Window counters, cleared by ResetCounters: children that left a chunk by division, spores, and those either refused.
        public int Emigrated { get; private set; }
        public int Spores { get; private set; }
        public int EmigrantRefused { get; private set; }
        // Snapshot: loaded chunks that hold two or more living species.
        public int ChunksContested { get; private set; }
        public int SpeciesAlive { get; private set; }
        public float DominantShare { get; private set; }
        public int SpeciesDefined => _speciesCount;
        public int Revision { get; private set; }
        public ChunkBiosphere[] Chunks => _active;
        public CellLook Look { get; }
        internal LongDictionary<ChunkBiosphere> ChunksByKey => _byKey;
        private CellRenderer _view;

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
                _fruitingBodies[k] = species[k].fruitingBody;
                var genome = species[k].genome ?? System.Array.Empty<CellGene>();
                for (int g = 0; g < math.min(genome.Length, CellProgram.GenomeSize); g++)
                    _founder[k * CellProgram.GenomeSize + g] = genome[g];
            }

            _programs.BindFounders(_founder);
            if (_table.Rejected > 0)
                RavineLog.Warning($"[Biosphere] {_table.Rejected} reaction(s) rejected: unbalanced elements or bad substance index");
        }

        public void ResetCounters()
        {
            Divisions = 0;
            Deaths = 0;
            Emigrated = 0;
            Spores = 0;
            EmigrantRefused = 0;
        }

        public unsafe void Tick(float dt, ChunkFoodIndex index, EnergyLedger ledger, int maxFood)
        {
            if (_disposed || index == null || !(dt > 0f)) return;
            CompletePending();

            if (!ReferenceEquals(_sinkIndex, index)) _ = index.Origins;
            _sinkIndex = index;
            index.Seeds = this;
            index.Grazing = this;
            ref readonly var p = ref SimulationRules.Frame.Biosphere;
            ChemistryView view = _table.View;
            dt *= p.TimeScale;

            SyncChunks(index, in p, in view, ref ledger.Flows);
            UpdateView();
            FlushDrops(index, ledger);
            FlushGrazes();
            if (_count == 0)
            {
                if (CellCount != 0) Revision++;
                CellCount = 0;
                DetritusStock = 0f;
                EnergyStock = 0f;
                ElementMass = float4.zero;
                _elementMassValid = true;
                SpeciesAlive = 0;
                DominantShare = 0f;
                System.Array.Clear(_speciesTotals, 0, _speciesTotals.Length);
                return;
            }

            Reseed(dt, in p);

            bool computeMass = ComputeMass || _massRequested;
            _massRequested = false;

            if (_slotsDirty) RebuildSlots();
            // The mass sum needs every chunk stepped.
            bool far = p.FarTicks > 1 && Observers != null && !computeMass;
            if (far) RefreshNear(p.FarDistance);
            float season = SeasonClock.Value(SimulationClock.Time);
            var fire = index.Map?.Events?.Fire;
            SyncEnvironment(index, season, fire);
            uint tick = _ticks++;
            uint seed = (uint)RavineRandom.RangeInt(1, int.MaxValue);
            ChunkSlot* slots = (ChunkSlot*)_slots.GetUnsafePtr();
            for (int i = 0; i < _count; i++)
            {
                ChunkBiosphere chunk = _active[i];
                ref ChunkSlot slot = ref UnsafeUtility.ArrayElementAsRef<ChunkSlot>(slots, i);
                if (far && _near.Near[i] == 0 && (chunk.Turn + tick) % (uint)p.FarTicks != 0u)
                {
                    chunk.Wait(ref slot, dt);
                    continue;
                }
                index.TryGetSoil(chunk.Key, out _, out _, out float soil);
                chunk.WriteTick(ref slot, soil, seed + (uint)i * 2654435761u, computeMass);
            }
            _handle = BiosphereStepJob.ScheduleAll(_slots, _count, in view, in p, _founder, _programs, dt, default);

            _pending = true;
            _pendingComputeMass = computeMass;
            _pendingCount = _count;
            _pendingMaxFood = maxFood;
            _pendingFruitSearchCells = p.FruitSearchCells;
            _pendingIndex = index;
            _pendingLedger = ledger;
            if (!Deferred) CompletePending();
        }

        private void SyncEnvironment(ChunkFoodIndex index, float season, TheRavine.Generator.FireEvent fire)
        {
            ChemistryView chem = _table.View;
            for (int i = 0; i < _count; i++)
            {
                ChunkBiosphere chunk = _active[i];
                chunk.Season = season;
                chunk.MutationMul = 1f;
                if (index.TryGetMoisture(chunk.Key, out float moisture)) chunk.Moisture = moisture;
                if (index.TryGetGround(chunk.Key, out TheRavine.Generator.ChunkData cd, out float[] humus))
                {
                    var dstHumus = chunk.Humus;
                    var dstComp = chunk.Compaction;
                    var srcComp = cd.Compaction;
                    bool hasComp = srcComp.IsCreated;
                    for (int s = 0; s < TheRavine.Generator.SoilGrid.Cells; s++)
                    {
                        dstHumus[s] = humus[s];
                        dstComp[s] = hasComp ? srcComp[s] : 0f;
                    }
                    chunk.HasSoil = true;
                    if (cd.Anomaly.Kind == TheRavine.Generator.AnomalyKind.SporeRift)
                        ApplySporeRift(chunk, in cd.Anomaly, in chem);
                }
                if (chunk.HadFire) chunk.ClearBurning();
            }

            if (fire == null || fire.BurningCount <= 0) return;
            foreach (var kv in fire.Burning)
            {
                int cellX = TheRavine.Extensions.Position2Int.GetX(kv.Key);
                int cellZ = TheRavine.Extensions.Position2Int.GetY(kv.Key);
                long chunkKey = TheRavine.Extensions.Position2Int.Pack(cellX >> 6, cellZ >> 6);
                if (!_byKey.TryGetValue(chunkKey, out ChunkBiosphere chunk)) continue;
                int sub = TheRavine.Generator.SoilGrid.OfLocalCell(cellX & 63, cellZ & 63);
                chunk.Burning[sub] = 1;
                chunk.HadFire = true;
            }
        }

        // Morphogens are non-matter signals (element mass stays conserved); mutation multiplier applies per division.
        public static void ApplySporeRift(ChunkBiosphere chunk, in TheRavine.Generator.ChunkAnomaly anomaly, in ChemistryView chem)
        {
            if (chunk == null || anomaly.Kind != TheRavine.Generator.AnomalyKind.SporeRift) return;
            chunk.MutationMul = 1f + math.max(anomaly.Secondary, 0f);
            if (chem.Morphogens <= 0 || !(anomaly.Strength > 0f)) return;

            int side = chunk.Field.Side;
            const float chunkWorld = CellTickJob.ChunkSide * TheRavine.Generator.MapGenerator.TerrainScale;
            float baseX = TheRavine.Extensions.Position2Int.GetX(chunk.Key) * chunkWorld;
            float baseZ = TheRavine.Extensions.Position2Int.GetY(chunk.Key) * chunkWorld;
            int fx = math.clamp((int)math.floor((anomaly.WorldPos.x - baseX) / chunkWorld * side), 0, side - 1);
            int fz = math.clamp((int)math.floor((anomaly.WorldPos.y - baseZ) / chunkWorld * side), 0, side - 1);
            var field = chunk.Field.Current;
            int offset = (fz * side + fx) * chem.Channels + chem.Substances;
            if (field[offset] < anomaly.Strength) field[offset] = anomaly.Strength;
        }

        private void RefreshNear(float distance)
        {
            var keys = _near.Keys(_count);
            for (int i = 0; i < _count; i++) keys[i] = _active[i].Key;
            _near.Refresh(Observers, _count, distance);
        }

        // Closes the tick that Tick scheduled. Readers of the cell arrays outside the chain must call it first.
        public void CompletePending()
        {
            if (!_pending) return;
            _pending = false;
            ChunkFoodIndex index = _pendingIndex;
            EnergyLedger ledger = _pendingLedger;
            _pendingIndex = null;
            _pendingLedger = null;

            _handle.Complete();
            _handle = default;
            ApplyFlips();
            Collect(index, ledger, _pendingMaxFood, _pendingFruitSearchCells, _pendingComputeMass);
            _view?.Collected();
        }

        // The job toggles each slot's flip and the fields follow it.
        // SyncChunks runs only after CompletePending.
        private unsafe void ApplyFlips()
        {
            ChunkSlot* slots = (ChunkSlot*)_slots.GetUnsafeReadOnlyPtr();
            for (int i = 0; i < _pendingCount; i++)
                if (slots[i].Ticks != 0) _active[i].Field.Apply(in slots[i]);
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
            float detritus = 0f;
            float energy = 0f;
            float4 mass = float4.zero;
            System.Array.Clear(_speciesTotals, 0, _speciesTotals.Length);

            for (int i = 0; i < _count; i++)
            {
                ChunkBiosphere chunk = _active[i];
                var sums = chunk.Sums;
                for (int k = 0; k < _speciesCount; k++) _speciesTotals[k] += chunk.SpeciesCells(k);
                cells  += chunk.CellCount;
                detritus += sums[CellTally.Detritus];
                energy += sums[CellTally.Energy];
                if (chunk.Waited) continue;

                float soilDrawn = index.DrawSoil(chunk.Key, sums[CellTally.Soil]);
                flows.CellSoilIntake += soilDrawn;
                flows.SoilRelease    += soilDrawn;
                flows.CellYield      += sums[CellTally.Yield];
                flows.CellApoptosis += chunk.Counters[CellTally.Apoptosis];
                flows.CellCull += chunk.Deaths - chunk.Counters[CellTally.Apoptosis] - chunk.Counters[CellTally.Starved];
                flows.CellReseed += sums[CellTally.Reseed];
                flows.CellFounded += chunk.Counters[CellTally.Founded];
                flows.FailedDivisions += chunk.Counters[CellTally.Failed];
                flows.CellStarved += chunk.Counters[CellTally.Starved];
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

                float rejected = sums[CellTally.Rejected];
                if (rejected > 0f)
                {
                    float2 at = ChunkFoodIndex.ChunkCenter(chunk.Key);
                    float stored = index.ReturnToSoil(at.x, at.y, rejected);
                    flows.SoilReturn += stored;
                    flows.GutRelease += stored;
                }

                float returned = sums[CellTally.EmigrantReturn];
                if (returned > 0f)
                {
                    float2 at = ChunkFoodIndex.ChunkCenter(chunk.Key);
                    float stored = index.ReturnToSoil(at.x, at.y, returned);
                    flows.SoilReturn += stored;
                    flows.CellEmigrantReturn += stored;
                }
                EmigrantRefused += chunk.Counters[CellTally.EmigrantRefused];
                CollectEmigrants(chunk, index, ref flows);

                CollectGrazes(chunk, index, ref flows);
                chunk.RebuildCellRows();

                var fruit = chunk.Fruit;
                int fruits = chunk.FruitCount;
                for (int f = 0; f < fruits; f++)
                {
                    int fSpecies = fruit[f].Species;
                    ObjectInfo fruitInfo = (uint)fSpecies < (uint)_speciesCount ? _fruitingBodies[fSpecies] : null;
                    if (index.HasPlantRoom(chunk.Key) && index.TryAddFruit(chunk.Key, fruit[f].Pos, fruitSearchCells, maxFood, out float nutrition,
                            chunk.FruitGenes, f * CellProgram.GenomeSize, fSpecies, true, fruit[f].Toxin, fruitInfo))
                    {
                        flows.FruitsPlaced++;
                        flows.FruitSource += math.max(0f, nutrition - fruit[f].Energy);
                        flows.FoodSpawn += nutrition;
                        continue;
                    }

                    if (SimulationRules.Frame.Biosphere.Selection)
                    {
                        int pos = fruit[f].Pos;
                        int parent = chunk.Occupancy[pos] - 1;
                        float refund = fruit[f].Energy;
                        if (parent >= 0) chunk.Energy[parent] += refund;
                        else
                        {
                            int patch = ((pos >> CellTickJob.ChunkShift) >> chunk.FieldShift) * chunk.Field.Side
                                + ((pos & (CellTickJob.ChunkSide - 1)) >> chunk.FieldShift);
                            detritus += refund;
                            sums[CellTally.Detritus] += refund;
                            chunk.Detritus[patch] += refund;
                        }
                        sums[CellTally.Energy] += refund;
                        energy += refund;
                        flows.CellFruitCost -= refund;
                        continue;
                    }

                    // A fruit with no place rots where its cell stands.
                    float2 at = ChunkFoodIndex.ChunkCenter(chunk.Key);
                    float stored = index.ReturnToSoil(at.x, at.y, fruit[f].Energy);
                    flows.SoilReturn    += stored;
                    flows.CellFruitCost -= stored;
                }

                if (computeMass)
                    mass += new float4(sums[CellTally.Mass], sums[CellTally.Mass + 1], sums[CellTally.Mass + 2], sums[CellTally.Mass + 3]);
                Divisions += chunk.Births;
                Deaths    += chunk.Deaths;
            }
            if (_agentGrazePendingCount > 0)
            {
                Array.Clear(_agentGrazePending, 0, _agentGrazePendingCount);
                _agentGrazePendingCount = 0;
            }

            int alive = 0, dominant = 0;
            for (int k = 0; k < _speciesCount; k++)
            {
                if (_speciesTotals[k] > 0) alive++;
                dominant = math.max(dominant, _speciesTotals[k]);
            }

            int contested = 0;
            for (int i = 0; i < _count; i++)
            {
                int present = 0;
                for (int k = 0; k < _speciesCount; k++) if (_active[i].SpeciesCells(k) > 0) present++;
                if (present >= 2) contested++;
            }
            ChunksContested = contested;

            SpeciesAlive  = alive;
            DominantShare = cells > 0 ? (float)dominant / cells : 0f;
            Revision++;
            CellCount   = cells;
            DetritusStock = detritus;
            EnergyStock = energy;
            ElementMass = computeMass ? mass : float4.zero;
            _elementMassValid = computeMass;
        }

        // For the log: walks every bonded cell, so it is not part of the tick.
        public unsafe int3 SampleBodies()
        {
            if (_disposed || _count == 0) return int3.zero;
            CompletePending();
            if (_slotsDirty) RebuildSlots();
            using var bodies = new NativeArray<int3>(_count, Allocator.TempJob);
            new CellBodyJob { Slots = (ChunkSlot*)_slots.GetUnsafeReadOnlyPtr(), Bodies = bodies }.Schedule(_count, 16).Complete();
            int3 total = int3.zero;
            for (int i = 0; i < _count; i++) total = new int3(total.xy + bodies[i].xy, math.max(total.z, bodies[i].z));
            return total;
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

        private void SyncChunks(ChunkFoodIndex index, in BiosphereParams p, in ChemistryView view, ref EnergyFlows flows)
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

                bool resumed = _sleeping.TryGetValue(key, out chunk);
                if (resumed) _sleeping.Remove(key);
                else chunk = new ChunkBiosphere(key, in p, in view, _programs) { World = this, Turn = _turns++, Soil = index.AltitudeSoil };
                if (!index.FillLandMask(key, chunk.Land, chunk.Height, out chunk.HeightRange))
                {
                    if (resumed) _sleeping.Add(key, chunk);
                    else chunk.Dispose();
                    allReady = false;
                    continue;
                }

                if (!resumed && _archived.TryGetValue(key, out byte[] record))
                {
                    _archived.Remove(key);
                    _archivedBytes -= record.Length + 12L;
                    if (record.Length > 0)
                    {
                        try
                        {
                            chunk.RestoreCells(record, _speciesCount, view.Types.Length);
                            resumed = true;
                        }
                        catch (Exception failure) when (failure is System.IO.IOException || failure is System.IO.InvalidDataException)
                        {
                            chunk.Dispose();
                            RavineLog.Warning("[Biosphere] Rejected chunk: " + failure.Message);
                            allReady = false;
                            continue;
                        }
                    }
                }
                if (resumed) flows.CellImport += chunk.EnergyStock;
                else if (!p.Selection || _founded.Add(key)) SeedFounders(chunk, in p);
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
                flows.CellExport += chunk.EnergyStock;
                if (p.Selection && _sleeping.Count < p.StreamCache) _sleeping.Add(chunk.Key, chunk);
                else
                {
                    if (p.Selection)
                    {
                        var record = chunk.CaptureCells();
                        long size = record.Length + 12L;
                        if (_archivedBytes + size <= TheRavine.Base.PopulationSnapshot.CellBytesMax)
                        {
                            _archived.Add(chunk.Key, record);
                            _archivedBytes += size;
                        }
                        else StreamOverflows++;
                    }
                    chunk.Dispose();
                }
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
                    if (!CellReseeder.SoilFeeds(chunk, pos)) break;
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
            return TryQueueDrop(cellX, cellZ, genes, offset, species, energy, false, 0L);
        }

        // The drop queue is flushed into the chunk seed queues before the next schedule, never while jobs run.
        private bool TryQueueDrop(int cellX, int cellZ, CellGene[] genes, int offset, int species, float energy, bool emigrant, long home, uint lineage = 0, int generation = 0)
        {
            if (_dropCount >= MaxDrops) return false;

            long key = TheRavine.Extensions.Position2Int.Pack(cellX >> 6, cellZ >> 6);
            if (!_byKey.TryGetValue(key, out ChunkBiosphere chunk)) return false;

            int pos = ((cellZ & 63) << 6) + (cellX & 63);
            if (chunk.Land[pos] == 0) return false;

            if (_dropCount == _drops.Length)
            {
                Array.Resize(ref _drops, _dropCount * 2);
                Array.Resize(ref _dropGenes, _dropCount * 2 * CellProgram.GenomeSize);
            }
            _drops[_dropCount] = new Drop { Lineage = lineage, Generation = generation, Key = key, Pos = pos, Species = species, Energy = energy, Emigrant = emigrant, Home = home };
            Array.Copy(genes, offset, _dropGenes, _dropCount * CellProgram.GenomeSize, CellProgram.GenomeSize);
            _dropCount++;
            return true;
        }

        // Children that left a chunk go to the drop queue of the chunk they land in; one that cannot return its energy to the soil at home.
        private const int SporeAttempts = 4;
        private CellGene[] _emigrantGenes = new CellGene[CellProgram.GenomeSize];

        private void CollectEmigrants(ChunkBiosphere chunk, ChunkFoodIndex index, ref EnergyFlows flows)
        {
            int n = chunk.EmigrantCount;
            if (n == 0) return;

            int spores = chunk.Counters[CellTally.Spores];
            flows.CellEmigrate += chunk.Sums[CellTally.Emigrated];
            Spores += spores;
            Emigrated += n - spores;

            int genome = CellProgram.GenomeSize;
            int homeX = TheRavine.Extensions.Position2Int.GetX(chunk.Key) << 6;
            int homeZ = TheRavine.Extensions.Position2Int.GetY(chunk.Key) << 6;
            for (int k = 0; k < n; k++)
            {
                EmigrantRequest e = chunk.Emigrants[k];
                for (int g = 0; g < genome; g++) _emigrantGenes[g] = chunk.EmigrantGenes[k * genome + g];

                int fromX = homeX + (e.Pos & 63);
                int fromZ = homeZ + (e.Pos >> 6);
                bool queued = false;
                if (e.Dist > 0f)
                {
                    // A spore tries a few directions at its distance and takes the first loaded land cell.
                    for (int attempt = 0; attempt < SporeAttempts && !queued; attempt++)
                    {
                        float angle = RavineRandom.RangeFloat(0f, math.PI * 2f);
                        queued = TryQueueEmigrant(fromX + (int)math.round(math.cos(angle) * e.Dist), fromZ + (int)math.round(math.sin(angle) * e.Dist),
                            e, chunk.Key);
                    }
                }
                else queued = TryQueueEmigrant(fromX + e.Dx, fromZ + e.Dz, e, chunk.Key);

                if (queued) continue;
                EmigrantRefused++;
                float2 at = ChunkFoodIndex.ChunkCenter(chunk.Key);
                float stored = index.ReturnToSoil(at.x, at.y, e.Energy);
                flows.SoilReturn += stored;
                flows.CellEmigrantReturn += stored;
            }
        }

        private bool TryQueueEmigrant(int cellX, int cellZ, in EmigrantRequest e, long home)
        {
            if (!(e.Energy > 0f)) return false;
            return TryQueueDrop(cellX, cellZ, _emigrantGenes, 0, e.Species, e.Energy, true, home, e.Lineage, e.Generation);
        }

        private void FlushDrops(ChunkFoodIndex index, EnergyLedger ledger)
        {
            if (_dropCount == 0) return;
            ref var flows = ref ledger.Flows;
            for (int k = 0; k < _dropCount; k++)
            {
                Drop d = _drops[k];
                bool loaded = _byKey.TryGetValue(d.Key, out ChunkBiosphere chunk);
                if (loaded && chunk.QueueCarriedSeed(d.Pos, d.Energy, d.Species, _dropGenes, k * CellProgram.GenomeSize, d.Emigrant, d.Lineage, d.Generation)) continue;

                float2 at = ChunkFoodIndex.ChunkCenter(d.Emigrant && !loaded ? d.Home : d.Key);
                float stored = index.ReturnToSoil(at.x, at.y, d.Energy);
                flows.SoilReturn += stored;
                if (d.Emigrant)
                {
                    flows.CellEmigrantReturn += stored;
                    EmigrantRefused++;
                }
                else flows.GutRelease += stored;
            }
            _dropCount = 0;
        }

        public bool TryQueueGraze(float2 position, long critter)
        {
            if (_disposed || critter < 0 || _grazeAskCount >= MaxGrazeAsks) return false;

            int cellX = (int)math.floor(position.x / TheRavine.Generator.MapGenerator.TerrainScale);
            int cellZ = (int)math.floor(position.y / TheRavine.Generator.MapGenerator.TerrainScale);
            long key = TheRavine.Extensions.Position2Int.Pack(cellX >> 6, cellZ >> 6);
            if (!_byKey.ContainsKey(key)) return false;

            if (_grazeAskCount == _grazeAsks.Length) Array.Resize(ref _grazeAsks, _grazeAskCount * 2);
            _grazeAsks[_grazeAskCount++] = new GrazeAsk { Key = key, Pos = ((cellZ & 63) << 6) + (cellX & 63), Critter = critter };
            return true;
        }

        public bool TryQueueAgentGraze(float2 position, ICellGrazeReceiver receiver)
        {
            if (_disposed || receiver == null || _grazeAskCount >= MaxGrazeAsks || _agentGrazeQueueCount >= MaxGrazeAsks) return false;

            int cellX = (int)math.floor(position.x / TheRavine.Generator.MapGenerator.TerrainScale);
            int cellZ = (int)math.floor(position.y / TheRavine.Generator.MapGenerator.TerrainScale);
            long key = TheRavine.Extensions.Position2Int.Pack(cellX >> 6, cellZ >> 6);
            if (!_byKey.ContainsKey(key)) return false;

            int ticket = _agentGrazeQueueCount;
            if (ticket == _agentGrazeQueue.Length) Array.Resize(ref _agentGrazeQueue, _agentGrazeQueue.Length * 2);
            _agentGrazeQueue[ticket] = receiver;
            _agentGrazeQueueCount = ticket + 1;

            if (_grazeAskCount == _grazeAsks.Length) Array.Resize(ref _grazeAsks, _grazeAskCount * 2);
            _grazeAsks[_grazeAskCount++] = new GrazeAsk { Key = key, Pos = ((cellZ & 63) << 6) + (cellX & 63), Critter = -(ticket + 1L) };
            return true;
        }

        public bool TryFindNearestCell(float worldX, float worldZ, float radiusWorld, out long worldCell, out float distance)
        {
            worldCell = 0L;
            distance = -1f;
            if (_disposed || _count == 0 || !(radiusWorld > 0f)) return false;

            float scale = TheRavine.Generator.MapGenerator.TerrainScale;
            float invScale = 1f / scale;
            float half = 0.5f * scale;
            float r2 = radiusWorld * radiusWorld;

            int minCellX = (int)math.floor((worldX - radiusWorld) * invScale);
            int maxCellX = (int)math.floor((worldX + radiusWorld) * invScale);
            int minCellZ = (int)math.floor((worldZ - radiusWorld) * invScale);
            int maxCellZ = (int)math.floor((worldZ + radiusWorld) * invScale);

            int minChunkX = minCellX >> 6, maxChunkX = maxCellX >> 6;
            int minChunkZ = minCellZ >> 6, maxChunkZ = maxCellZ >> 6;

            float bestSqr = float.MaxValue;
            long bestCell = 0L;
            bool found = false;

            for (int chz = minChunkZ; chz <= maxChunkZ; chz++)
            for (int chx = minChunkX; chx <= maxChunkX; chx++)
            {
                if (!_byKey.TryGetValue(TheRavine.Extensions.Position2Int.Pack(chx, chz), out ChunkBiosphere chunk) || !chunk.HasCellRows) continue;

                int baseX = chx << 6;
                int baseZ = chz << 6;
                int lz0 = math.max(minCellZ - baseZ, 0);
                int lz1 = math.min(maxCellZ - baseZ, 63);
                int lx0 = math.max(minCellX - baseX, 0);
                int lx1 = math.min(maxCellX - baseX, 63);
                if (lx0 > lx1 || lz0 > lz1) continue;

                ulong xMask = lx1 - lx0 == 63 ? ulong.MaxValue : (((1UL << (lx1 - lx0 + 1)) - 1UL) << lx0);
                ulong[] rows = chunk.CellRows;
                for (int lz = lz0; lz <= lz1; lz++)
                {
                    ulong row = rows[lz] & xMask;
                    if (row == 0UL) continue;

                    float dz = (baseZ + lz) * scale + half - worldZ;
                    float dz2 = dz * dz;
                    if (dz2 > r2 || dz2 >= bestSqr) continue;

                    while (row != 0UL)
                    {
                        int lx = math.tzcnt(row);
                        row &= row - 1UL;
                        float dx = (baseX + lx) * scale + half - worldX;
                        float sqr = dx * dx + dz2;
                        if (sqr > r2 || sqr >= bestSqr) continue;
                        bestSqr = sqr;
                        bestCell = TheRavine.Extensions.Position2Int.Pack(baseX + lx, baseZ + lz);
                        found = true;
                    }
                }
            }

            if (!found) return false;
            worldCell = bestCell;
            distance = math.sqrt(bestSqr);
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

        private void FlushGrazes()
        {
            if (_agentGrazeQueueCount > 0)
            {
                if (_agentGrazePending.Length < _agentGrazeQueueCount)
                    Array.Resize(ref _agentGrazePending, _agentGrazeQueue.Length);
                Array.Copy(_agentGrazeQueue, _agentGrazePending, _agentGrazeQueueCount);
                Array.Clear(_agentGrazeQueue, 0, _agentGrazeQueueCount);
                _agentGrazePendingCount = _agentGrazeQueueCount;
                _agentGrazeQueueCount = 0;
            }
            for (int k = 0; k < _grazeAskCount; k++)
            {
                GrazeAsk a = _grazeAsks[k];
                if (_byKey.TryGetValue(a.Key, out ChunkBiosphere chunk) && chunk.QueueGraze(a.Pos, a.Critter)) continue;
                if (a.Critter >= 0) AddGrazeResult(new GrazeResult { Critter = a.Critter, Pos = a.Pos, Position = CellCenter(a.Key, a.Pos) });
            }
            _grazeAskCount = 0;
        }

        private void CollectGrazes(ChunkBiosphere chunk, ChunkFoodIndex index, ref EnergyFlows flows)
        {
            int done = chunk.GrazeDone;
            for (int k = 0; k < done; k++)
            {
                GrazeResult r = chunk.GrazeResults[k];
                r.Position = CellCenter(chunk.Key, r.Pos);
                if (r.Critter >= 0)
                {
                    AddGrazeResult(r);
                    continue;
                }
                int ticket = (int)(-r.Critter - 1L);
                ICellGrazeReceiver receiver = (uint)ticket < (uint)_agentGrazePendingCount ? _agentGrazePending[ticket] : null;
                if (receiver != null && receiver.ReceiveGraze(r.Energy, r.Dose)) continue;
                if (!(r.Energy > 0f)) continue;
                float kept = index.ReturnToSoil(r.Position.x, r.Position.y, r.Energy);
                flows.SoilReturn += kept;
                flows.CellDeath += r.Energy - kept;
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
            if (wanted && _view == null) _view = CellRenderer.Create(this, Look);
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
            foreach (var chunk in _sleeping.Values) chunk.Dispose();
            _sleeping.Clear();
            for (int i = 0; i < _count; i++) _active[i].Dispose();
            _count = 0;
            _byKey.Clear();
            if (_slots.IsCreated) _slots.Dispose();
            _near.Dispose();
            if (_founder.IsCreated) _founder.Dispose();
            _programs.Dispose();
            _table.Dispose();
        }
    }
}
