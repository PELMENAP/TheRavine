using UnityEngine;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Profiling;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using TheRavine.EntityControl.Virology;
using TheRavine.EntitySystem.Critters;

public interface IFoodReceiver
{
    void ReceiveFood(float energy);
}

public struct ViralPayload
{
    public ushort[] Codons;
    public int      Count;
    public ulong    StrainId;
    public ulong    LineageId;
}

public struct FoodTraits
{
    public float Toxicity;
    public float Size;
    public float Meat;
}

public struct FoodClaim
{
    public float    Energy;
    public FoodKind Kind;
    public float    Toxicity;
    public bool     Pending;
    public bool     Infected;
    public int      Origin;
}

public readonly struct CorpseBite
{
    public readonly float Energy;
    public readonly float Remaining;
    public readonly bool  Infected;
    public readonly bool  Stays;

    private CorpseBite(float energy, float remaining, bool infected, bool stays)
    {
        Energy    = energy;
        Remaining = remaining;
        Infected  = infected;
        Stays     = stays;
    }

    public static CorpseBite Plan(bool hasRecord, float left, bool infected, float biteEnergy, float minEnergy)
    {
        if (!hasRecord) return default;

        float bite = math.min(left, biteEnergy);
        if (bite <= 0f) return new CorpseBite(0f, left, false, false);

        float remaining = left - bite;
        return new CorpseBite(bite, remaining, infected, remaining >= minEnergy);
    }
}

public sealed partial class ChunkFoodIndex : ISeedSite
{
    private const int   Size       = MapGenerator.TerrainSide;
    private const int   ChunkShift = 6;
    private const int   ChunkMask  = Size - 1;
    private const float InvTerrainScale   = 1f / MapGenerator.TerrainScale;
    private const float HalfCell   = MapGenerator.TerrainScale * 0.5f;
    private readonly MapGenerator _map;
    private readonly ObjectInfoRegistry _registry;
    private readonly ObjectInfo[] _foodByKind = new ObjectInfo[(int)FoodKind.Meat + 1];
    private bool _foodTableBuilt;
    private bool[] _foodTable = System.Array.Empty<bool>();
    public const int MaxPlantSpecies = 16;
    private readonly ObjectInfo[] _plants = new ObjectInfo[MaxPlantSpecies];
    // Prefab id -> plant species + 1; 0 for anything that is not a plant.
    private byte[] _plantSlot = System.Array.Empty<byte>();
    private int _plantCount;
    private readonly LongDictionary<FoodChunk> _chunks = new(64);
    private readonly LongDictionary<float> _meat = new(32);
    private double _foodIn, _foodOut, _soilIn, _soilOut, _meatIn, _meatOut;
    private double _corpseSpoil, _corpseSoilReturn;

    public void TakeStreamFlows(ref EnergyFlows flows)
    {
        flows.FoodImport  += (float)_foodIn;
        flows.FoodExport  += (float)_foodOut;
        flows.SoilImport  += (float)_soilIn;
        flows.SoilExport  += (float)_soilOut;
        flows.MeatImport  += (float)_meatIn;
        flows.MeatExport  += (float)_meatOut;
        flows.CorpseSpoil += (float)_corpseSpoil;
        flows.SoilReturn  += (float)_corpseSoilReturn;
        _foodIn = _foodOut = _soilIn = _soilOut = _meatIn = _meatOut = 0d;
        _corpseSpoil = _corpseSoilReturn = 0d;
    }

    private double _foodTotal;
    private double _meatTotal;
    private double _soilTotal;
    private readonly LongDictionary<ViralPayload> _payloads = new(16);
    private readonly LongDictionary<int> _taboo = new(16);
    private readonly LongDictionary<double> _unreachable = new(16);
    private readonly LongDictionary<int> _fruit = new(16);

    private FruitOrigin _origins;
    public FruitOrigin Origins => _origins ??= new FruitOrigin();
    public ISeedSink Seeds { get; set; }
    public TheRavine.EntitySystem.Biosphere.IGrazeSite Grazing { get; set; }

    public CritterSystem Critters { get; set; }
    public int FoodCount { get; private set; }
    public int FruitEaten { get; private set; }
    public int FruitCount => _fruit.Count;

    public ChunkFoodIndex(MapGenerator map, ObjectInfoRegistry registry)
    {
        _map      = map;
        _registry = registry;
        int capacity = math.ceilpow2(math.max(16, map != null ? map.LoadedChunkCount : 0));
        _pruneKeys = new long[capacity];
        _ecologyKeys = new long[capacity];
    }

    private ObjectInfo FoodByKind(FoodKind kind)
    {
        if (!_foodTableBuilt) BuildFoodTable();
        return _foodByKind[(int)kind];
    }

    private void BuildFoodTable()
    {
        if (_registry.Count == 0) return;

        var table = new bool[_registry.IdCapacity];
        _plantSlot = new byte[_registry.IdCapacity];
        _plantCount = 0;
        for (int i = 0; i < _registry.Count; i++)
        {
            ObjectInfo info = _registry.GetDense(i);
            if (info == null || !info.IsFood) continue;
            if ((uint)info.Id < (uint)table.Length) table[info.Id] = true;
            // A made thing is food where it lies, but the ground does not sprout it.
            if (info.IsCrafted) continue;
            _foodByKind[(int)info.FoodKind] ??= info;
            if (info.FoodKind != FoodKind.Plant || _plantCount >= MaxPlantSpecies || (uint)info.Id >= (uint)_plantSlot.Length) continue;
            _plants[_plantCount] = info;
            _plantSlot[info.Id] = (byte)++_plantCount;
        }
        _foodTable = table;
        ChunkData.SetFoodTable(table);
        BuildGnawTable();
        _foodTableBuilt = true;
    }

    public int PlantSpeciesCount => _plantCount;

    public ObjectInfo PlantSpecies(int species) => _plants[species];

    public int PlantsIn(long chunkKey, int species) => _chunks.TryGetValue(chunkKey, out FoodChunk fc) ? fc.Plants[species] : 0;

    // Living plants plus wooden objects in the chunk at the world position. Zero allocation.
    public int BiomassAt(float2 position)
    {
        int cx = (int)math.floor(position.x * InvTerrainScale) >> ChunkShift;
        int cz = (int)math.floor(position.y * InvTerrainScale) >> ChunkShift;
        if (!_chunks.TryGetValue(Position2Int.Pack(cx, cz), out FoodChunk fc)) return 0;
        return fc.Count + fc.Gnaw.WoodTotal;
    }

    // Living plants of every species over all indexed chunks; into has MaxPlantSpecies slots.
    public void CountPlants(int[] into)
    {
        System.Array.Clear(into, 0, into.Length);
        foreach (var kv in _chunks)
            for (int s = 0; s < _plantCount; s++) into[s] += kv.Value.Plants[s];
    }

    private void CountPlant(FoodChunk fc, int prefabId, int delta)
    {
        if ((uint)prefabId >= (uint)_plantSlot.Length || _plantSlot[prefabId] == 0) return;
        int s = _plantSlot[prefabId] - 1;
        fc.Plants[s] = math.max(fc.Plants[s] + delta, 0);
    }

    internal bool IsSettlementFood(int id) => FoodInfoOf(id) != null;
    internal bool IsSettlementFuel(int id) => GnawKindOf(id) is GnawLivingWood or GnawDeadWood;

    private ObjectInfo FoodInfoOf(int prefabId)
    {
        ObjectInfo info = _registry.Get(prefabId);
        return info != null && info.IsFood ? info : null;
    }

    private sealed class FoodChunk
    {
        public readonly ulong[] Rows     = new ulong[Size];
        public readonly ulong[] PrevRows = new ulong[Size];
        public readonly ulong[] Infected = new ulong[Size];
        public readonly byte[]  Maturity = new byte[Size * Size];
        public readonly int[]   Plants   = new int[MaxPlantSpecies];
        public readonly GnawBlocks Gnaw  = new();
        public readonly float[] TreeSeeds   = new float[MaxTreeSpecies];
        public readonly float[] TreeSprouts = new float[MaxTreeSpecies];
        public int   Count;
        public int   BuiltFoodRevision = -1;
        public int   BuiltEpoch = -1;
        public ChunkData Source;
        public float Fertility = -1f;
        // Mean AltitudeSoil share of the chunk, below 0 until the first visit. Not saved: the relief gives it back.
        public float Altitude = -1f;
        public float Richness => math.max(Fertility, 0f) * (Altitude < 0f ? 1f : Altitude);
        public float Depletion;
        public float SoilEnergy;
        public readonly float[] Humus = new float[SoilGrid.Cells];
        public double FoodEnergy;
        public float MaturityBudget;
        public float GrowthBudget;
        public float Moisture;
        public double LastEcology = -1.0;

        public void Reset()
        {
            System.Array.Clear(Rows, 0, Rows.Length);
            System.Array.Clear(Infected, 0, Infected.Length);
            System.Array.Clear(Maturity, 0, Maturity.Length);
            System.Array.Clear(Plants, 0, Plants.Length);
            Gnaw.Reset();
            ClearSeeds();
            Count          = 0;
            BuiltFoodRevision = -1;
            BuiltEpoch     = -1;
            Source         = null;
            Fertility      = -1f;
            Altitude       = -1f;
            Depletion      = 0f;
            SoilEnergy     = 0f;
            System.Array.Clear(Humus, 0, Humus.Length);
            FoodEnergy     = 0.0;
            MaturityBudget = 0f;
            GrowthBudget   = 0f;
            Moisture       = 0f;
            LastEcology    = -1.0;
        }

        public void ClearSeeds()
        {
            System.Array.Clear(TreeSeeds, 0, TreeSeeds.Length);
            System.Array.Clear(TreeSprouts, 0, TreeSprouts.Length);
        }
    }

    private FoodChunk[] _freeChunks = new FoodChunk[8];
    private int _freeChunkCount;

    private FoodChunk RentChunk()
    {
        _keysDirty = true;
        return _freeChunkCount > 0 ? _freeChunks[--_freeChunkCount] : new FoodChunk();
    }

    private void ReturnChunk(FoodChunk fc)
    {
        _keysDirty = true;
        _foodTotal -= fc.FoodEnergy;
        _soilTotal -= fc.SoilEnergy;
        fc.Reset();
        if (_freeChunkCount == _freeChunks.Length) System.Array.Resize(ref _freeChunks, _freeChunks.Length << 1);
        _freeChunks[_freeChunkCount++] = fc;
    }

    private struct LargeClaim
    {
        public long          Cell;
        public double        Time;
        public IFoodReceiver Eater;
    }

    private LargeClaim[] _claims = new LargeClaim[8];
    private int _claimCount;

    private long[] _pruneKeys;
    private long[] _ecologyKeys;
    private int _ecologyKeyCount;
    private int _ecologyCursor;
    private float _sliceBudget;
    private FoodZone[] _zones = System.Array.Empty<FoodZone>();
    private int _zoneCount;
    private bool _keysDirty = true;

    public static float2 CellCenter(long cell)
        => new float2(Position2Int.GetX(cell) * MapGenerator.TerrainScale + HalfCell,
                      Position2Int.GetY(cell) * MapGenerator.TerrainScale + HalfCell);

    public static long CellOf(float wx, float wz)
        => Position2Int.Pack((int)math.floor(wx * InvTerrainScale), (int)math.floor(wz * InvTerrainScale));

    public float ReturnToSoil(float wx, float wz, float amount)
    {
        float stored = amount * SimulationRules.Frame.SoilReturnFraction;
        if (_map == null || !(stored > 0f)) return 0f;

        long cell = CellOf(wx, wz);
        var fc = Resolve(Position2Int.Pack(Position2Int.GetX(cell) >> ChunkShift, Position2Int.GetY(cell) >> ChunkShift), out _);
        if (fc == null) return 0f;

        AddSoilAt(fc, SoilGrid.OfWorld(wx, wz), stored);
        return stored;
    }

    public float ReturnToSoilLocal(long chunkKey, NativeArray<float> deathBySubCell)
    {
        float fraction = SimulationRules.Frame.SoilReturnFraction;
        if (_map == null || !(fraction > 0f) || !deathBySubCell.IsCreated) return 0f;

        var fc = Resolve(chunkKey, out _);
        if (fc == null) return 0f;

        float stored = 0f;
        int count = math.min(deathBySubCell.Length, SoilGrid.Cells);
        for (int sub = 0; sub < count; sub++)
        {
            float died = deathBySubCell[sub];
            if (!(died > 0f)) continue;
            float before = fc.Humus[sub];
            float after = math.max(0f, before + died * fraction);
            fc.Humus[sub] = after;
            stored += after - before;
        }
        if (stored != 0f) Commit(fc, stored);
        return stored;
    }

    public float Tread(float2 position, float2 velocity, float maxEnergy, float dt)
    {
        float speedSq = math.lengthsq(velocity);
        if (!(speedSq > 0f)) return GroundSpeedAt(position);
        long runKey = long.MinValue;
        ChunkData runChunk = null;
        return TreadMoving(position, math.sqrt(speedSq), maxEnergy, dt, ref runKey, ref runChunk);
    }

    internal float TreadMoving(float2 position, float speed, float maxEnergy, float dt, ref long runKey, ref ChunkData runChunk)
    {
        if (_map == null) return 1f;

        long key = SoilGrid.ChunkOfWorld(position.x, position.y);
        if (key != runKey)
        {
            runKey = key;
            runChunk = _map.TryGetChunk(key, out ChunkData found) ? found : null;
        }
        if (runChunk == null) return 1f;

        return TreadCell(runChunk, SoilGrid.OfWorld(position.x, position.y), speed, maxEnergy, dt, in SimulationRules.Frame);
    }

    private static float TreadCell(ChunkData chunk, int sub, float speed, float maxEnergy, float dt, in SimulationRules.RulesFrame r)
    {
        chunk.AddCompaction(sub, Compaction.TreadAmount(maxEnergy, speed, dt, in r));
        return GroundSpeed(chunk.Compaction[sub], in r);
    }

    public void TreadBatch(NativeArray<int2> cells, NativeArray<float> speed, NativeArray<float> maxEnergy, NativeArray<float> seconds, int count,
        NativeArray<float> groundSpeed)
    {
        ref readonly var r = ref SimulationRules.Frame;
        long runKey = long.MinValue;
        ChunkData cd = null;
        for (int i = 0; i < count; i++)
        {
            int2 cell = cells[i];
            long key = Position2Int.Pack(cell.x >> ChunkShift, cell.y >> ChunkShift);
            if (key != runKey)
            {
                runKey = key;
                cd = _map != null && _map.TryGetChunk(key, out ChunkData found) ? found : null;
            }
            if (cd == null) { groundSpeed[i] = 1f; continue; }

            int sub = SoilGrid.OfLocalCell(cell.x & (Size - 1), cell.y & (Size - 1));
            groundSpeed[i] = TreadCell(cd, sub, speed[i], maxEnergy[i], seconds[i], in r);
        }
    }

    public float ReturnToSoilBatch(NativeArray<int2> cells, NativeArray<float> amount, int count)
    {
        if (_map == null) return 0f;
        float fraction = SimulationRules.Frame.SoilReturnFraction;
        float total = 0f;
        long runKey = long.MinValue;
        FoodChunk fc = null;
        for (int i = 0; i < count; i++)
        {
            float stored = amount[i] * fraction;
            if (!(stored > 0f)) continue;

            int2 cell = cells[i];
            long key = Position2Int.Pack(cell.x >> ChunkShift, cell.y >> ChunkShift);
            if (key != runKey)
            {
                runKey = key;
                fc = Resolve(key, out _);
            }
            if (fc == null) continue;

            AddSoilAt(fc, SoilGrid.OfLocalCell(cell.x & (Size - 1), cell.y & (Size - 1)), stored);
            total += stored;
        }
        return total;
    }

    public float HumusAt(float2 position)
    {
        long key = SoilGrid.ChunkOfWorld(position.x, position.y);
        return _chunks.TryGetValue(key, out FoodChunk fc) ? fc.Humus[SoilGrid.OfWorld(position.x, position.y)] : 0f;
    }

    public float GroundSpeedAt(float2 position)
    {
        if (_map == null || !_map.TryGetChunk(SoilGrid.ChunkOfWorld(position.x, position.y), out ChunkData cd) || cd == null) return 1f;
        return GroundSpeed(cd.Compaction[SoilGrid.OfWorld(position.x, position.y)], in SimulationRules.Frame);
    }

    public static float GroundSpeed(float compaction, in SimulationRules.RulesFrame r) => math.lerp(1f, r.CompactionSpeedMul, compaction);

    public int CopyChunkKeys(ref long[] buffer)
        => _map != null ? _map.CopyLoadedChunkKeys(ref buffer) : 0;

    public int ChunkSetVersion => _map != null ? _map.ChunkSetVersion : 0;

    private FoodChunk Resolve(long chunkKey, out ChunkData cd)
    {
        if (_map == null)
        {
            cd = null;
            return null;
        }
        if (!_foodTableBuilt) BuildFoodTable();

        if (!_map.TryGetChunk(chunkKey, out cd) || cd == null)
        {
            if (_chunks.TryRemove(chunkKey, out FoodChunk stale))
            {
                FoodCount -= stale.Count;
                ReleaseChunkState(chunkKey, stale);
                ReturnChunk(stale);
            }
            cd = null;
            return null;
        }

        if (cd.EcologyPending && !_foodTableBuilt) return null;

        if (!_chunks.TryGetValue(chunkKey, out FoodChunk fc))
        {
            fc = RentChunk();
            _chunks[chunkKey] = fc;
        }

        if (fc.BuiltFoodRevision != cd.FoodRevision || fc.BuiltEpoch != cd.Epoch || !ReferenceEquals(fc.Source, cd))
        {
            using var rebuild = RebuildMarker.Auto();
            int oldCount = fc.Count;

            bool entering = fc.BuiltEpoch != cd.Epoch || !ReferenceEquals(fc.Source, cd);
            if (entering)
            {
                ReleaseChunkState(chunkKey, fc);
                fc.Fertility = -1f;
                fc.Altitude = -1f;
                fc.Depletion = 0f;
                _soilTotal -= fc.SoilEnergy;
                fc.SoilEnergy = 0f;
                System.Array.Clear(fc.Humus, 0, fc.Humus.Length);
                fc.ClearSeeds();
            }

            System.Array.Copy(fc.Rows, fc.PrevRows, Size);
            System.Array.Clear(fc.Rows, 0, Size);
            System.Array.Clear(fc.Plants, 0, MaxPlantSpecies);
            fc.Count = 0;

            for (int i = 0; i < cd.Objects.Length; i++)
            {
                ObjectInstInfo info = cd.Objects[i];
                if (info.BaseLevel != 0) continue;
                if ((uint)info.PrefabID >= (uint)_foodTable.Length || !_foodTable[info.PrefabID]) continue;

                if ((uint)info.PrimaryIdx >= (uint)ChunkData.BuildCells) continue;

                int idx = MapGenerator.TerrainIdxOfBuild(info.PrimaryIdx);
                int lz = idx / Size;
                int lx = idx - lz * Size;
                ulong bit = 1UL << lx;
                if ((fc.Rows[lz] & bit) != 0UL) continue;

                fc.Rows[lz] |= bit;
                fc.Count++;
                CountPlant(fc, info.PrefabID, 1);
            }

            int baseX = Position2Int.GetX(chunkKey) << ChunkShift;
            int baseZ = Position2Int.GetY(chunkKey) << ChunkShift;

            for (int z = 0; z < Size; z++)
            {
                ulong now     = fc.Rows[z];
                ulong removed = fc.PrevRows[z] & ~now;
                ulong added   = now & ~fc.PrevRows[z];

                fc.Infected[z] &= now;

                while (removed != 0UL)
                {
                    int lx = math.tzcnt(removed);
                    removed &= removed - 1UL;
                    ReleaseCell(fc, z * Size + lx, Position2Int.Pack(baseX + lx, baseZ + z));
                }

                while (added != 0UL)
                {
                    fc.Maturity[z * Size + math.tzcnt(added)] = 0;
                    added &= added - 1UL;
                }
            }

            fc.BuiltFoodRevision = _foodTableBuilt ? cd.FoodRevision : -1;
            fc.BuiltEpoch        = cd.Epoch;
            fc.Source            = cd;

            AddFood(fc, ScanFood(fc, cd) - fc.FoodEnergy);
            if (entering) _foodIn += fc.FoodEnergy;
            FoodCount += fc.Count - oldCount;
        }

        if (cd.EcologyPending) RestoreChunk(fc, cd, chunkKey);
        return fc;
    }

    public void RestoreLoadedChunk(long chunkKey) => Resolve(chunkKey, out _);

    public void CaptureChunk(long chunkKey, ChunkData cd)
    {
        if (cd.EcologyPending || !_chunks.TryGetValue(chunkKey, out FoodChunk fc) || !ReferenceEquals(fc.Source, cd)) return;

        var ecology = new ChunkEcology { Fertility = fc.Fertility, Depletion = fc.Depletion, SoilEnergy = fc.SoilEnergy, Humus = new float[SoilGrid.Cells] };
        System.Array.Copy(fc.Humus, ecology.Humus, SoilGrid.Cells);
        CaptureSeeds(fc, ecology);
        int baseX = Position2Int.GetX(chunkKey) << ChunkShift;
        int baseZ = Position2Int.GetY(chunkKey) << ChunkShift;
        for (int z = 0; z < Size; z++)
        {
            ulong row = fc.Rows[z];
            while (row != 0UL)
            {
                int x = math.tzcnt(row);
                row &= row - 1UL;
                long cell = Position2Int.Pack(baseX + x, baseZ + z);
                if (!_meat.TryGetValue(cell, out float energy)) continue;
                var corpse = new ChunkCorpse { Cell = z * Size + x, Energy = energy };
                _taboo.TryGetValue(cell, out corpse.TabooColony);
                if ((fc.Infected[z] & (1UL << x)) != 0UL && _payloads.TryGetValue(cell, out ViralPayload payload) && payload.Codons != null && payload.Count > 0)
                {
                    corpse.StrainId = payload.StrainId;
                    corpse.LineageId = payload.LineageId;
                    corpse.Codons = new ushort[payload.Count];
                    System.Array.Copy(payload.Codons, corpse.Codons, payload.Count);
                }
                ecology.Corpses.Add(corpse);
            }
        }
        cd.Ecology = ecology;
    }

    private void RestoreChunk(FoodChunk fc, ChunkData cd, long chunkKey)
    {
        var ecology = cd.Ecology;
        if (ecology == null) return;
        cd.Ecology = null;
        cd.EcologyPending = false;
        fc.Fertility = ecology.Fertility;
        fc.Depletion = ecology.Depletion;
        System.Array.Clear(fc.Humus, 0, SoilGrid.Cells);
        float restored = 0f;
        if (ecology.Humus != null)
            for (int i = 0; i < SoilGrid.Cells; i++) { fc.Humus[i] = ecology.Humus[i]; restored += fc.Humus[i]; }
        _soilIn += restored - fc.SoilEnergy;
        double beforeMeat = _meatTotal;
        Commit(fc, restored - fc.SoilEnergy);
        RestoreSeeds(fc, ecology);
        int baseX = Position2Int.GetX(chunkKey) << ChunkShift;
        int baseZ = Position2Int.GetY(chunkKey) << ChunkShift;
        foreach (var corpse in ecology.Corpses)
        {
            if (!TryFood(cd, corpse.Cell, out ObjectInfo food) || food.FoodKind != FoodKind.Meat) continue;
            int x = corpse.Cell & ChunkMask;
            int z = corpse.Cell / Size;
            long cell = Position2Int.Pack(baseX + x, baseZ + z);
            SetMeat(cell, corpse.Energy);
            if (corpse.TabooColony != 0) _taboo[cell] = corpse.TabooColony;
            if (corpse.Codons != null && corpse.Codons.Length > 0)
            {
                var payload = new ViralPayload { Codons = ViralPayloadPool.Rent(), Count = corpse.Codons.Length,
                    StrainId = corpse.StrainId, LineageId = corpse.LineageId };
                System.Array.Copy(corpse.Codons, payload.Codons, payload.Count);
                _payloads[cell] = payload;
                fc.Infected[z] |= 1UL << x;
            }
        }
        _meatIn += _meatTotal - beforeMeat;
        cd.EcologyDirty = false;
    }

    private void MarkEcology(long cell)
    {
        long key = Position2Int.Pack(Position2Int.GetX(cell) >> ChunkShift, Position2Int.GetY(cell) >> ChunkShift);
        if (_map != null && _map.TryGetChunk(key, out ChunkData cd)) cd.EcologyDirty = true;
    }

    private void DropFruit(long cell)
    {
        if (_fruit.Count == 0) return;
        if (_fruit.TryRemove(cell, out int block) && block >= 0) Origins.Release(block);
    }

    private void ReleaseCell(FoodChunk fc, int idx, long cell)
    {
        fc.Infected[idx / Size] &= ~(1UL << (idx & ChunkMask));
        fc.Maturity[idx] = 0;
        RemoveMeat(cell);
        _taboo.Remove(cell);
        _unreachable.Remove(cell);
        DropFruit(cell);
        DropPayload(cell);
    }

    private void ReleaseChunkState(long chunkKey, FoodChunk fc)
    {
        _foodOut += fc.FoodEnergy;
        _soilOut += fc.SoilEnergy;
        double beforeMeat = _meatTotal;
        _keysDirty = true;
        int baseX = Position2Int.GetX(chunkKey) << ChunkShift;
        int baseZ = Position2Int.GetY(chunkKey) << ChunkShift;

        for (int z = 0; z < Size; z++)
        {
            ulong row = fc.Rows[z];
            while (row != 0UL)
            {
                int lx = math.tzcnt(row);
                row &= row - 1UL;
                ReleaseCell(fc, z * Size + lx, Position2Int.Pack(baseX + lx, baseZ + z));
            }
            fc.Rows[z] = 0UL;
            fc.Infected[z] = 0UL;
        }
        _meatOut += beforeMeat - _meatTotal;
        System.Array.Clear(fc.Plants, 0, MaxPlantSpecies);
    }

    public void PruneUnloaded()
    {
        if (_map == null || _chunks.Count == 0) return;

        EnsureKeyBuffer(_chunks.Count);

        int n = 0;
        foreach (var kv in _chunks)
        {
            if (!_map.TryGetChunk(kv.Key, out ChunkData cd) || cd == null || !ReferenceEquals(kv.Value.Source, cd))
                _pruneKeys[n++] = kv.Key;
        }

        int removed = 0;
        for (int i = 0; i < n; i++)
        {
            if (!_chunks.TryRemove(_pruneKeys[i], out FoodChunk fc)) continue;
            removed += fc.Count;
            ReleaseChunkState(_pruneKeys[i], fc);
            ReturnChunk(fc);
        }

        FoodCount -= removed;
    }

    private void EnsureKeyBuffer(int count)
    {
        if (_pruneKeys.Length < count) _pruneKeys = new long[math.ceilpow2(count)];
    }

    private static readonly ProfilerMarker FindFoodMarker = new("ChunkFoodIndex.TryFindNearestFood");

    public bool TryFindNearestFood(float worldX, float worldZ, float radiusWorld,
        out long worldCell, out float distance, int excludeColony = 0)
    {
        using var scope = FindFoodMarker.Auto();
        PerceptionCounters.Food++;
        bool filter = excludeColony != 0 && _taboo.Count > 0;
        bool skipUnreachable = _unreachable.Count > 0;
        double nowTime = skipUnreachable ? SimulationClock.TimeD : 0d;
        worldCell = 0L;
        distance  = -1f;

        if (_map == null || radiusWorld <= 0f) return false;

        float r2 = radiusWorld * radiusWorld;

        int minCellX = (int)math.floor((worldX - radiusWorld) * InvTerrainScale);
        int maxCellX = (int)math.floor((worldX + radiusWorld) * InvTerrainScale);
        int minCellZ = (int)math.floor((worldZ - radiusWorld) * InvTerrainScale);
        int maxCellZ = (int)math.floor((worldZ + radiusWorld) * InvTerrainScale);

        int minChunkX = minCellX >> ChunkShift, maxChunkX = maxCellX >> ChunkShift;
        int minChunkZ = minCellZ >> ChunkShift, maxChunkZ = maxCellZ >> ChunkShift;

        float bestSqr = float.MaxValue;
        long  bestCell = 0L;
        bool  found = false;

        for (int chz = minChunkZ; chz <= maxChunkZ; chz++)
        for (int chx = minChunkX; chx <= maxChunkX; chx++)
        {
            var fc = Resolve(Position2Int.Pack(chx, chz), out _);
            if (fc == null || fc.Count == 0) continue;

            int baseX = chx << ChunkShift;
            int baseZ = chz << ChunkShift;

            int lz0 = minCellZ - baseZ; if (lz0 < 0) lz0 = 0;
            int lz1 = maxCellZ - baseZ; if (lz1 > Size - 1) lz1 = Size - 1;

            int lx0 = minCellX - baseX; if (lx0 < 0) lx0 = 0;
            int lx1 = maxCellX - baseX; if (lx1 > Size - 1) lx1 = Size - 1;
            if (lx0 > lx1 || lz0 > lz1) continue;

            ulong xMask = lx1 - lx0 == 63
                ? ulong.MaxValue
                : (((1UL << (lx1 - lx0 + 1)) - 1UL) << lx0);

            for (int lz = lz0; lz <= lz1; lz++)
            {
                ulong row = fc.Rows[lz] & xMask;
                if (row == 0UL) continue;

                float wz = (baseZ + lz) * MapGenerator.TerrainScale + HalfCell - worldZ;
                float dz2 = wz * wz;
                if (dz2 > r2 || dz2 >= bestSqr) continue;

                while (row != 0UL)
                {
                    int lx = math.tzcnt(row);
                    row &= row - 1UL;

                    float wx = (baseX + lx) * MapGenerator.TerrainScale + HalfCell - worldX;
                    float sqr = wx * wx + dz2;
                    if (sqr > r2 || sqr >= bestSqr) continue;
                    if (filter && _taboo.TryGetValue(Position2Int.Pack(baseX + lx, baseZ + lz), out int owner)
                        && owner == excludeColony) continue;
                    if (skipUnreachable && _unreachable.TryGetValue(Position2Int.Pack(baseX + lx, baseZ + lz), out double until)
                        && until > nowTime) continue;

                    bestSqr  = sqr;
                    bestCell = Position2Int.Pack(baseX + lx, baseZ + lz);
                    found    = true;
                }
            }
        }

        if (!found) return false;

        worldCell = bestCell;
        distance  = math.sqrt(bestSqr);
        return true;
    }

    private bool TryLocate(long cell, out FoodChunk fc, out ChunkData cd, out int idx, out ObjectInfo food)
    {
        int cellX = Position2Int.GetX(cell);
        int cellZ = Position2Int.GetY(cell);
        food = null;
        idx  = (cellZ & ChunkMask) * Size + (cellX & ChunkMask);

        fc = Resolve(Position2Int.Pack(cellX >> ChunkShift, cellZ >> ChunkShift), out cd);
        if (fc == null) return false;
        return TryFindFoodObject(cd, idx, out food, out _);
    }

    // Single rule for locating a ground food object across rebuild, lookup, maturation, wilting and removal.
    private bool TryFindFoodObject(ChunkData cd, int terrainIdx, out ObjectInfo food, out int buildIdx)
    {
        for (int s = 0; s < MapGenerator.BuildPerTerrain; s++)
        {
            buildIdx = MapGenerator.BuildOfTerrain(terrainIdx, s);
            if (!cd.TryGetObject(buildIdx, out ObjectInstInfo info) || info.PrimaryIdx != buildIdx) continue;
            food = FoodInfoOf(info.PrefabID);
            if (food != null) return true;
        }

        buildIdx = MapGenerator.BuildAnchorOf(terrainIdx);
        food = null;
        return false;
    }

    public bool TryGetKind(long cell, out FoodKind kind, out bool infected)
    {
        infected = false;
        kind     = FoodKind.Plant;
        if (!TryLocate(cell, out var fc, out _, out int idx, out ObjectInfo food)) return false;
        kind     = food.FoodKind;
        infected = (fc.Infected[idx / Size] & (1UL << (idx & ChunkMask))) != 0UL;
        return true;
    }

    // How much more than a grown one a made thing feeds.
    public float YieldOfThing(long cell) => TryLocate(cell, out _, out _, out _, out ObjectInfo food) ? food.YieldMul : 1f;

    public bool TryGetTraits(long cell, out FoodTraits traits, out bool infected)
    {
        traits   = default;
        infected = false;
        if (!TryLocate(cell, out var fc, out _, out int idx, out ObjectInfo food)) return false;
        traits   = SimulationRules.Frame.TraitsOf(food.FoodKind);
        infected = (fc.Infected[idx / Size] & (1UL << (idx & ChunkMask))) != 0UL;
        return true;
    }

    private float NutritionOf(FoodChunk fc, int idx, ObjectInfo food)
    {
        ref readonly var r = ref SimulationRules.Frame;
        return Nutrition(food.FoodKind, food.YieldMul, fc.Maturity[idx], in r);
    }

    public static float Nutrition(FoodKind kind, float yieldMul, byte age, in SimulationRules.RulesFrame r)
    {
        if (kind == FoodKind.Large) return r.LargeFoodEnergy * yieldMul;
        float maturity = age * (1f / 255f);
        float energy = r.EatEnergyFood * yieldMul * math.lerp(r.FoodMinNutritionFraction, 1f, maturity);
        return kind == FoodKind.Toxic ? energy * r.ToxicNutritionMul : energy;
    }

    public void CancelMeal(long cell, IFoodReceiver eater)
    {
        int slot = FindClaim(cell);
        if (slot >= 0 && ReferenceEquals(_claims[slot].Eater, eater)) RemoveClaimAt(slot);
    }

    public bool TryClaim(long cell, IFoodReceiver eater, double now, out FoodClaim claim, bool takeOrigin = false)
    {
        claim = default;
        claim.Origin = FruitOrigin.None;
        if (!TryLocate(cell, out var fc, out var cd, out int idx, out ObjectInfo food)) return false;

        FoodKind kind  = food.FoodKind;
        claim.Kind     = kind;
        claim.Toxicity = SimulationRules.Frame.TraitsOf(kind).Toxicity;

        if (kind == FoodKind.Meat) return BiteMeat(fc, cd, idx, cell, ref claim);

        if (kind == FoodKind.Large)
        {
            double window = SimulationRules.Frame.LargeFoodWindow;
            int slot = FindClaim(cell);
            if (slot < 0 || ReferenceEquals(_claims[slot].Eater, eater) || now - _claims[slot].Time > window)
            {
                if (slot < 0) slot = AddClaim();
                _claims[slot] = new LargeClaim { Cell = cell, Time = now, Eater = eater };
                claim.Pending = true;
                return true;
            }

            float available = NutritionOf(fc, idx, food);
            float share = available * math.saturate(SimulationRules.Frame.LargeFoodShare);
            if (!RemoveAt(fc, cd, idx, cell, out claim.Infected)) return false;

            var partner = _claims[slot].Eater;
            RemoveClaimAt(slot);
            bool alive = partner != null && !(partner is UnityEngine.Object unityPartner && unityPartner == null);
            if (alive) partner.ReceiveFood(share);
            claim.Energy = alive ? available - share : available;
            return true;
        }

        claim.Energy = NutritionOf(fc, idx, food);
        int origin = FruitOrigin.None;
        bool fruit = _fruit.Count > 0 && _fruit.TryGetValue(cell, out origin);
        // The eater takes the origin block over; RemoveAt then finds none to free.
        if (fruit && takeOrigin && origin >= 0) _fruit[cell] = FruitOrigin.None;
        bool taken = RemoveAt(fc, cd, idx, cell, out claim.Infected);
        if (!taken)
        {
            if (fruit && takeOrigin && origin >= 0) _fruit[cell] = origin;
            return false;
        }
        if (fruit)
        {
            FruitEaten++;
            if (takeOrigin) claim.Origin = origin;
        }
        return true;
    }

    private bool BiteMeat(FoodChunk fc, ChunkData cd, int idx, long cell, ref FoodClaim claim)
    {
        ref readonly var r = ref SimulationRules.Frame;
        if (!_meat.TryGetValue(cell, out float left))
        {
            left = r.CorpseFallbackEnergy;
            SetMeat(cell, left);
        }
        int  lz        = idx / Size;
        ulong bit      = 1UL << (idx & ChunkMask);
        bool infected  = (fc.Infected[lz] & bit) != 0UL;

        var bite = CorpseBite.Plan(true, left, infected, r.CorpseBiteEnergy, r.CorpseMinEnergy);
        claim.Energy   = bite.Energy;
        claim.Infected = bite.Infected;

        if (bite.Stays)
        {
            SetMeat(cell, bite.Remaining);
            fc.Infected[lz] &= ~bit;
            return true;
        }

        if (bite.Energy <= 0f) return false;
        if (!RemoveAt(fc, cd, idx, cell, out _)) return false;
        if (bite.Remaining > 0f)
        {
            float2 at = CellCenter(cell);
            float stored = ReturnToSoil(at.x, at.y, bite.Remaining);
            _corpseSoilReturn += stored;
            _corpseSpoil      += bite.Remaining - stored;
        }
        return true;
    }

    public bool TryTakePayload(long cell, out ViralPayload payload)
    {
        if (!_payloads.TryRemove(cell, out payload)) return false;
        MarkEcology(cell);
        return true;
    }

    private void DropPayload(long cell)
    {
        if (_payloads.TryRemove(cell, out var payload)) { ViralPayloadPool.Release(ref payload); MarkEcology(cell); }
    }

    private bool RemoveAt(FoodChunk fc, ChunkData cd, int idx, long cell, out bool infected)
    {
        int lz = idx / Size;
        int lx = idx & ChunkMask;
        infected = (fc.Infected[lz] & (1UL << lx)) != 0UL;

        if (!TryFindFoodObject(cd, idx, out ObjectInfo food, out int buildIdx)) return false;
        double energy = food.FoodKind != FoodKind.Meat ? NutritionOf(fc, idx, food) : 0.0;
        int prefabId = food.Id;
        if (!cd.RemoveObject(buildIdx)) return false;
        CountPlant(fc, prefabId, -1);
        _map.Commands?.TouchTerrainCell(cell);

        fc.Infected[lz] &= ~(1UL << lx);
        fc.Maturity[idx] = 0;
        fc.BuiltFoodRevision = cd.FoodRevision;
        fc.Depletion = math.min(1f, fc.Depletion + SimulationRules.Frame.PastureDepletionPerEat);
        cd.EcologyDirty = true;
        AddFood(fc, -energy);

        RemoveMeat(cell);
        _taboo.Remove(cell);
        _unreachable.Remove(cell);
        DropFruit(cell);
        if (!infected) DropPayload(cell);

        if (TryFindFoodObject(cd, idx, out ObjectInfo remaining, out _))
        {
            fc.Rows[lz] |= 1UL << lx;
            CountPlant(fc, remaining.Id, 1);
            if (remaining.FoodKind != FoodKind.Meat) AddFood(fc, NutritionOf(fc, idx, remaining));
        }
        else
        {
            fc.Rows[lz] &= ~(1UL << lx);
            fc.Count--;
            FoodCount--;
        }
        return true;
    }

    // Puts an object on a free, dry terrain cell.
    private bool TryStand(ChunkData cd, int cellX, int cellZ, ObjectInfo what, int amount)
    {
        int idx = (cellZ & ChunkMask) * Size + (cellX & ChunkMask);
        if (cd.TerrainCellOccupied(idx)) return false;

        float h = cd.HeightRaw[idx];
        if (MapGenerator.AboveWater(_map.Ravine, h, cellZ * MapGenerator.TerrainScale, SimulationRules.Frame.WaterLevel) <= 0f) return false;

        var info = new ObjectInstInfo(
            new Vector3(cellX * MapGenerator.TerrainScale + HalfCell, h, cellZ * MapGenerator.TerrainScale + HalfCell), what.Id, amount);

        System.Span<int> secondary = stackalloc int[ObjectInstInfo.MaxSecondary];
        int secondaryCount = Footprint.ResolveLocalIdxs(what, cellX, cellZ, secondary);
        if (secondaryCount < 0 || !cd.TryAddObject(MapGenerator.BuildAnchorOf(idx), in info, secondary[..secondaryCount])) return false;
        _map.Commands?.TouchTerrainCell(Position2Int.Pack(cellX, cellZ));
        return true;
    }

    private bool AddAt(FoodChunk fc, ChunkData cd, int cellX, int cellZ, FoodKind kind)
        => AddAt(fc, cd, cellX, cellZ, kind, FoodByKind(kind));

    private bool AddAt(FoodChunk fc, ChunkData cd, int cellX, int cellZ, FoodKind kind, ObjectInfo food)
    {
        int lx  = cellX & ChunkMask;
        int lz  = cellZ & ChunkMask;
        int idx = lz * Size + lx;
        if (food == null || !TryStand(cd, cellX, cellZ, food, kind == FoodKind.Meat ? 1 : food.DefaultAmount)) return false;

        fc.Rows[lz] |= 1UL << lx;
        fc.Maturity[idx] = 0;
        fc.Count++;
        CountPlant(fc, food.Id, 1);
        fc.BuiltFoodRevision = cd.FoodRevision;
        if (kind != FoodKind.Meat) AddFood(fc, NutritionOf(fc, idx, food));

        FoodCount++;
        return true;
    }

    public int InfectNearby(float2 position, int radiusCells, int maxCells, in ViralPayload source)
    {
        if (_map == null || source.Codons == null || source.Count <= 0 || maxCells <= 0) return 0;

        int cx = (int)math.floor(position.x * InvTerrainScale);
        int cz = (int)math.floor(position.y * InvTerrainScale);
        int infected = 0;

        for (int dz = -radiusCells; dz <= radiusCells; dz++)
        for (int dx = -radiusCells; dx <= radiusCells; dx++)
        {
            int x = cx + dx, z = cz + dz;
            var fc = Resolve(Position2Int.Pack(x >> ChunkShift, z >> ChunkShift), out _);
            if (fc == null) continue;

            int   lz  = z & ChunkMask;
            ulong bit = 1UL << (x & ChunkMask);
            if ((fc.Rows[lz] & bit) == 0UL || (fc.Infected[lz] & bit) != 0UL) continue;

            long cell = Position2Int.Pack(x, z);
            var copy = new ViralPayload
            {
                Codons    = ViralPayloadPool.Rent(),
                Count     = math.min(source.Count, InfectionService.PayloadCapacity),
                StrainId  = source.StrainId,
                LineageId = source.LineageId,
            };
            System.Array.Copy(source.Codons, copy.Codons, copy.Count);

            fc.Infected[lz] |= bit;
            DropPayload(cell);
            _payloads[cell] = copy;
            MarkEcology(cell);
            if (++infected >= maxCells) return infected;
        }
        return infected;
    }

    public bool TryAddCorpse(float2 position, float energy, ref ViralPayload payload, bool hasPayload, int tabooColony = 0,
        bool fallback = false)
    {
        ref readonly var r = ref SimulationRules.Frame;
        if (_map == null || energy <= r.CorpseMinEnergy || FoodByKind(FoodKind.Meat) == null)
        {
            ViralPayloadPool.Release(ref payload);
            return false;
        }

        int cx = (int)math.floor(position.x * InvTerrainScale);
        int cz = (int)math.floor(position.y * InvTerrainScale);
        int search = math.max(0, r.CorpseSearchCells) + (fallback ? math.max(0, r.CorpseFallbackCells) : 0);

        for (int ring = 0; ring <= search; ring++)
        for (int dz = -ring; dz <= ring; dz++)
        for (int dx = -ring, stride = math.abs(dz) == ring ? 1 : 2 * ring; dx <= ring; dx += stride)
        {
            int x = cx + dx, z = cz + dz;
            var fc = Resolve(Position2Int.Pack(x >> ChunkShift, z >> ChunkShift), out ChunkData cd);
            if (fc == null || !AddAt(fc, cd, x, z, FoodKind.Meat)) continue;

            long cell = Position2Int.Pack(x, z);
            SetMeat(cell, energy);
            LastCorpseCell = cell;
            if (tabooColony != 0) _taboo[cell] = tabooColony;
            DropPayload(cell);
            if (hasPayload && payload.Codons != null && payload.Count > 0)
            {
                int idx = (z & ChunkMask) * Size + (x & ChunkMask);
                fc.Infected[idx / Size] |= 1UL << (idx & ChunkMask);
                _payloads[cell] = payload;
                payload = default;
            }
            else ViralPayloadPool.Release(ref payload);
            return true;
        }
        ViralPayloadPool.Release(ref payload);
        return false;
    }

    // A thing that is no food: first merges onto a nearby stack of the same object, else takes the nearest free cell.
    public bool TryLeaveObject(float2 position, int objectId, int amount)
    {
        ObjectInfo info = _registry?.Get(objectId);
        if (_map == null || info == null || info.IsFood || amount <= 0) return false;
        if (!_foodTableBuilt) BuildFoodTable();

        var item = info.InventoryItemInfo;
        int maxStack = item != null && item.maxItemsInInventorySlot > 0 ? item.maxItemsInInventorySlot : int.MaxValue;
        int cx = (int)math.floor(position.x * InvTerrainScale);
        int cz = (int)math.floor(position.y * InvTerrainScale);
        int search = math.max(1, SimulationRules.Frame.CorpseSearchCells);
        int remaining = amount;

        for (int ring = 0; ring <= search && remaining > 0; ring++)
        for (int dz = -ring; dz <= ring && remaining > 0; dz++)
        for (int dx = -ring, stride = math.abs(dz) == ring ? 1 : 2 * ring; dx <= ring && remaining > 0; dx += stride)
        {
            int x = cx + dx, z = cz + dz;
            if (!_map.TryGetChunk(Position2Int.Pack(x >> ChunkShift, z >> ChunkShift), out ChunkData cd)) continue;
            int idx = (z & ChunkMask) * Size + (x & ChunkMask);
            if (!cd.TryGetTerrainCellObject(idx, out ObjectInstInfo existing, out int buildIdx) || existing.PrefabID != info.Id) continue;
            if (!cd.TryAddObjectAmount(buildIdx, info.Id, remaining, maxStack, out int added)) continue;
            remaining -= added;
            _map.Commands?.TouchTerrainCell(Position2Int.Pack(x, z));
        }
        if (remaining <= 0) return true;

        for (int ring = 0; ring <= search; ring++)
        for (int dz = -ring; dz <= ring; dz++)
        for (int dx = -ring, stride = math.abs(dz) == ring ? 1 : 2 * ring; dx <= ring; dx += stride)
        {
            int x = cx + dx, z = cz + dz;
            if (_map.TryGetChunk(Position2Int.Pack(x >> ChunkShift, z >> ChunkShift), out ChunkData cd) && TryStand(cd, x, z, info, remaining)) return true;
        }
        return remaining < amount;
    }

    private const int SoilCellAttempts = 4;

    public AltitudeSoil AltitudeSoil => _map != null ? _map.AltitudeSoil : default;

    public void SetFoodZones(FoodZone[] zones, int count)
    {
        _zones = zones ?? System.Array.Empty<FoodZone>();
        _zoneCount = zones == null ? 0 : math.clamp(count, 0, zones.Length);
    }

    private static readonly ProfilerMarker TickEcologyMarker = new("ChunkFoodIndex.TickEcology");
    private static readonly ProfilerMarker RebuildMarker = new("ChunkFoodIndex.Rebuild");
    private static readonly ProfilerMarker FertilityMarker = new("ChunkFoodIndex.Fertility");
    private static readonly ProfilerMarker MaturationMarker = new("ChunkFoodIndex.Maturation");
    private static readonly ProfilerMarker WiltMarker = new("ChunkFoodIndex.Wilt");
    private static readonly ProfilerMarker CompactionMarker = new("ChunkFoodIndex.Compaction");
    private static readonly ProfilerMarker CorpsesMarker = new("ChunkFoodIndex.Corpses");
    private static readonly ProfilerMarker GrowMarker = new("ChunkFoodIndex.GrowPlants");
    private static readonly ProfilerMarker TreesMarker = new("ChunkFoodIndex.GrowTrees");

    public void TickEcologyFrame(float frameDt, float globalDt, double now, bool winter,
        out float maturedEnergy, out float spoiledEnergy, out float soilReleased,
        out float wiltedEnergy, out float soilStored)
    {
        using var scope = TickEcologyMarker.Auto();
        TickEcologySlice(frameDt, now, winter, out maturedEnergy, out soilReleased, out wiltedEnergy, out soilStored);
        spoiledEnergy = globalDt > 0f ? TickEcologyGlobal(globalDt, now, ref soilStored) : 0f;
    }

    public void TickEcology(float dt, double now, bool winter,
        out float maturedEnergy, out float spoiledEnergy, out float soilReleased,
        out float wiltedEnergy, out float soilStored)
    {
        maturedEnergy = 0f;
        spoiledEnergy = 0f;
        soilReleased  = 0f;
        wiltedEnergy  = 0f;
        soilStored    = 0f;
        if (_map == null || dt <= 0f) return;

        RefreshEcologyKeys();
        for (int k = 0; k < _ecologyKeyCount; k++)
        {
            long key = _ecologyKeys[k];
            var fc = Resolve(key, out ChunkData cd);
            if (fc == null) continue;
            fc.LastEcology = now;
            TickChunkEcology(key, fc, cd, dt, now, winter, ref maturedEnergy, ref soilReleased, ref wiltedEnergy, ref soilStored);
        }
        spoiledEnergy = TickEcologyGlobal(dt, now, ref soilStored);
    }

    public void TickEcologySlice(float frameDt, double now, bool winter,
        out float maturedEnergy, out float soilReleased, out float wiltedEnergy, out float soilStored)
    {
        maturedEnergy = 0f;
        soilReleased  = 0f;
        wiltedEnergy  = 0f;
        soilStored    = 0f;
        if (_map == null || !(frameDt > 0f)) return;

        ref readonly var r = ref SimulationRules.Frame;
        RefreshEcologyKeys();
        int n = _ecologyKeyCount;
        if (n == 0) return;

        _sliceBudget += n * frameDt / r.EcologyTickInterval;
        int budget = (int)math.ceil(_sliceBudget);
        if (budget <= 0) return;
        _sliceBudget -= budget;
        int limit = SliceLimit(n, frameDt, in r);
        if (budget > limit)
        {
            budget = limit;
            _sliceBudget = 0f;
        }
        if (_ecologyCursor >= n) _ecologyCursor = 0;

        for (int k = 0; k < budget; k++)
        {
            long key = _ecologyKeys[_ecologyCursor];
            if (++_ecologyCursor == n) _ecologyCursor = 0;

            var fc = Resolve(key, out ChunkData cd);
            if (fc == null) continue;

            if (fc.LastEcology < 0.0)
            {
                fc.LastEcology = now;
                RefreshSoil(fc, cd, in r);
                continue;
            }

            float dt = math.min((float)(now - fc.LastEcology), r.EcologyMaxStep);
            fc.LastEcology = now;
            if (!(dt > 0f)) continue;
            TickChunkEcology(key, fc, cd, dt, now, winter, ref maturedEnergy, ref soilReleased, ref wiltedEnergy, ref soilStored);
        }
    }

    // The most chunks one frame takes of n. Never so few that a chunk would wait longer than EcologyMaxStep,
    // which is all the time a visit can make up for.
    private static int SliceLimit(int n, float frameDt, in SimulationRules.RulesFrame r)
    {
        if (r.EcologyMaxChunksPerFrame <= 0) return n;
        int frames = math.max((int)math.min(r.EcologyMaxStep / frameDt, n), 1);
        return math.min(math.max(r.EcologyMaxChunksPerFrame, (n + frames - 1) / frames), n);
    }

    public double EcologyTimeOf(long chunkKey) => _chunks.TryGetValue(chunkKey, out FoodChunk fc) ? fc.LastEcology : -1.0;

    private void RefreshEcologyKeys()
    {
        if (!_keysDirty) return;
        _keysDirty = false;
        if (_ecologyKeys.Length < _chunks.Count) _ecologyKeys = new long[math.ceilpow2(_chunks.Count)];
        int count = 0;
        foreach (var kv in _chunks) _ecologyKeys[count++] = kv.Key;
        _ecologyKeyCount = count;
    }

    private void TickChunkEcology(long key, FoodChunk fc, ChunkData cd, float dt, double now, bool winter,
        ref float maturedEnergy, ref float soilReleased, ref float wiltedEnergy, ref float soilStored)
    {
        ref readonly var r = ref SimulationRules.Frame;
        float matSteps = r.FoodMaturityPerSecond * 255f * dt;
        float recovery = r.PastureRecoveryPerSecond * dt;
        bool  soilBound = r.SoilReturnFraction > 0f && r.SoilPerDepletion > 0f;
        float keepCompaction = math.exp2(-dt / r.CompactionHalfLife);
        float wiltP     = winter && r.WinterWiltTau > 0f ? 1f - math.exp(-dt / r.WinterWiltTau) : 0f;

        RefreshSoil(fc, cd, in r);

        if (fc.Count > 0)
        {
            float multiplier = _zoneCount == 0 ? 1f : FoodZone.MultiplierAt(_zones, _zoneCount, ChunkCenter(key), now);
            fc.MaturityBudget += matSteps * multiplier;
        }
        int steps = (int)fc.MaturityBudget;
        if (steps > 0)
        {
            fc.MaturityBudget -= steps;
            using (MaturationMarker.Auto()) maturedEnergy += AgeFood(fc, cd, steps, in r);
        }

        if (wiltP > 0f && fc.Count > 0)
        {
            float wilted;
            using (WiltMarker.Auto()) wilted = WiltPlants(fc, cd, key, wiltP, in r);
            float stored = wilted * r.SoilReturnFraction;
            AddSoil(fc, stored);
            soilStored    += stored;
            wiltedEnergy  += wilted - stored;
        }

        using (CompactionMarker.Auto()) cd.RelaxCompaction(keepCompaction);

        float recovered = recovery;
        if (soilBound)
        {
            recovered = math.min(math.min(recovery, fc.Depletion), fc.SoilEnergy / r.SoilPerDepletion);
            float used = math.min(fc.SoilEnergy, recovered * r.SoilPerDepletion);
            AddSoil(fc, -used);
            soilReleased  += used;
        }
        float previousDepletion = fc.Depletion;
        fc.Depletion = math.max(0f, fc.Depletion - recovered);
        if (fc.Depletion != previousDepletion) cd.EcologyDirty = true;
    }

    private static float PlantCapacity(FoodChunk fc, in SimulationRules.RulesFrame r) => r.FoodChunkCapacity * fc.Richness;

    // A chunk not indexed yet, or with no fertility computed, has room: nothing has grown in it.
    public bool HasPlantRoom(long chunkKey)
        => !_chunks.TryGetValue(chunkKey, out FoodChunk fc)
        || fc.Fertility < 0f || fc.Count < PlantCapacity(fc, in SimulationRules.Frame);

    // The external energy input of the world: plants grow on fertile, rested, loose soil until the chunk is full,
    // faster in summer than in winter and after rain. season is SeasonClock.Value. Returns the energy of the new plants.
    public float GrowPlants(float dt, float season = 0f)
    {
        ref readonly var r = ref SimulationRules.Frame;
        if (_map == null || !(dt > 0f) || !(r.FoodGrowthRate > 0f)) return 0f;
        using var scope = GrowMarker.Auto();

        float rate = r.FoodGrowthRate * SeasonRate(season, in r);
        var weather = _map.Events?.Weather;
        float keep = r.PlantMoistureHalfLife > 0f ? math.exp2(-dt / r.PlantMoistureHalfLife) : 0f;
        float grown = 0f;
        RefreshEcologyKeys();
        for (int k = 0; k < _ecologyKeyCount; k++)
        {
            long key = _ecologyKeys[k];
            if (!_chunks.TryGetValue(key, out FoodChunk fc) || fc.Fertility < 0f) continue;
            if (weather != null) fc.Moisture = Moisten(fc.Moisture, weather.WetnessAt(ChunkCenter(key)), keep);
            float capacity = PlantCapacity(fc, in r);
            if (!(fc.Count < capacity)) continue;

            float rain = weather != null ? RainGrowth(fc.Moisture, in r) : 1f;
            fc.GrowthBudget += rate * rain * fc.Richness * (1f - fc.Depletion) * (1f - fc.Count / capacity) * dt;
            if (fc.GrowthBudget < 1f) continue;

            fc = Resolve(key, out ChunkData cd);
            if (fc == null) continue;
            int sprouts = (int)fc.GrowthBudget;
            fc.GrowthBudget -= sprouts;
            for (int s = 0; s < sprouts && fc.Count < capacity; s++) grown += Sprout(fc, cd, key, in r);
        }
        return grown;
    }

    // The soil under mushrooms keeps the rain longer than the surface does.
    public static float Moisten(float moisture, float wetness, float keep) => math.max(moisture * keep, math.saturate(wetness));

    // A world without weather grows at the plain rate.
    public static float RainGrowth(float moisture, in SimulationRules.RulesFrame r)
        => math.max(math.lerp(r.PlantDryGrowth, r.PlantWetGrowth, math.saturate(moisture)), 0f);

    // The poverty of high ground is already in the growth rate of the chunk; the cell only prefers the lower, richer places of it.
    private int PickSoilCell(ChunkData cd)
    {
        AltitudeSoil soil = AltitudeSoil;
        int idx = RavineRandom.RangeInt(0, ChunkData.TerrainCells);
        for (int attempt = 1; attempt < SoilCellAttempts && RavineRandom.RangeFloat() >= soil.ShareAt(cd.HeightRaw[idx]); attempt++)
            idx = RavineRandom.RangeInt(0, ChunkData.TerrainCells);
        return idx;
    }

    private float Sprout(FoodChunk fc, ChunkData cd, long key, in SimulationRules.RulesFrame r)
    {
        int idx = PickSoilCell(cd);
        if (RavineRandom.RangeFloat() < cd.CompactionAt(SoilGrid.OfCellIndex(idx)) * r.CompactionFertilityLoss) return 0f;

        int x = (Position2Int.GetX(key) << ChunkShift) + (idx & ChunkMask);
        int z = (Position2Int.GetY(key) << ChunkShift) + idx / Size;
        ObjectInfo plant = PickPlant(fc, in r);
        return AddAt(fc, cd, x, z, FoodKind.Plant, plant) ? NutritionOf(fc, idx, plant) : 0f;
    }

    // A species sprouts in proportion to its plants already in the chunk, plus the immigration weight.
    private ObjectInfo PickPlant(FoodChunk fc, in SimulationRules.RulesFrame r)
    {
        if (_plantCount == 0) return null;
        float immigration = math.max(r.PlantImmigrationWeight, 0f);
        float total = immigration * _plantCount;
        for (int s = 0; s < _plantCount; s++) total += fc.Plants[s];
        if (!(total > 0f)) return _plants[RavineRandom.RangeInt(0, _plantCount)];

        float roll = RavineRandom.RangeFloat() * total;
        for (int s = 0; s < _plantCount; s++)
        {
            roll -= fc.Plants[s] + immigration;
            if (roll < 0f) return _plants[s];
        }
        return _plants[_plantCount - 1];
    }

    public float TickEcologyGlobal(float dt, double now, ref float soilStored)
    {
        if (_map == null || !(dt > 0f)) return 0f;
        ref readonly var r = ref SimulationRules.Frame;
        float spoiled;
        using (CorpsesMarker.Auto()) spoiled = TickMeat(dt, in r, ref soilStored);
        ExpireClaims(now, r.LargeFoodWindow);
        ExpireUnreachable(now);
        return spoiled;
    }

    public bool FillLandMask(long chunkKey, NativeArray<byte> mask, NativeArray<float> heights)
        => FillLandMask(chunkKey, mask, heights, out _, false);

    public bool FillLandMask(long chunkKey, NativeArray<byte> mask, NativeArray<float> heights, out float2 range, bool needRange = true)
    {
        range = default;
        if (_map == null) return false;
        var fc = Resolve(chunkKey, out ChunkData cd);
        if (fc == null) return false;

        if (needRange) range = cd.TerrainRange();
        int baseZ = Position2Int.GetY(chunkKey) << ChunkShift;
        float water = SimulationRules.Frame.WaterLevel;
        for (int idx = 0; idx < ChunkData.TerrainCells; idx++)
        {
            float z = (baseZ + idx / Size) * MapGenerator.TerrainScale;
            float h = cd.HeightRaw[idx];
            heights[idx] = h;
            mask[idx] = (byte)(MapGenerator.AboveWater(_map.Ravine, h, z, water) > 0f ? 1 : 0);
        }
        return true;
    }

    public const int FoodBlocksPerChunk = 64;

    // The critter world asks for every loaded chunk on each of its ticks, so the blocks are written eight at
    // a time: a NativeArray write per block is what that refresh costs.
    public void FillFoodBlocks(long chunkKey, NativeArray<byte> plant)
    {
        bool stocked = _chunks.TryGetValue(chunkKey, out FoodChunk fc) && fc.Count > 0;

        for (int bz = 0; bz < 8; bz++)
        {
            ulong counts = 0UL;
            if (stocked)
                for (int lz = bz << 3; lz < (bz + 1) << 3; lz++) counts += BitsPerByte(fc.Rows[lz]);
            plant.ReinterpretStore(bz << 3, counts);
        }
    }

    // The cells of the chunk that hold food, wood and stone, 64 rows of 64 bits each: what a 3x3 search can find at all.
    public void FillReachRows(long chunkKey, NativeArray<ulong> food, NativeArray<ulong> wood, NativeArray<ulong> stone)
    {
        bool known = _chunks.TryGetValue(chunkKey, out FoodChunk fc);
        NativeArray<ulong>.Copy(known ? fc.Rows : NoRows, food);

        GnawBlocks gnaw = null;
        if (known && _map.TryGetChunk(chunkKey, out ChunkData cd) && ReferenceEquals(fc.Source, cd))
        {
            gnaw = fc.Gnaw;
            RefreshGnaw(gnaw, cd);
        }
        NativeArray<ulong>.Copy(gnaw != null ? gnaw.WoodRows : NoRows, wood);
        NativeArray<ulong>.Copy(gnaw != null ? gnaw.StoneRows : NoRows, stone);
    }

    private static readonly ulong[] NoRows = new ulong[Size];

    // Each byte of the result is the number of set bits in that byte of the row: at most 8, so eight rows add up
    // without carrying over.
    private static ulong BitsPerByte(ulong row)
    {
        row -= (row >> 1) & 0x5555555555555555UL;
        row = (row & 0x3333333333333333UL) + ((row >> 2) & 0x3333333333333333UL);
        return (row + (row >> 4)) & 0x0F0F0F0F0F0F0F0FUL;
    }

    public int CopyFruitCells(ref long[] buffer)
    {
        int n = _fruit.Count;
        if (buffer.Length < n) buffer = new long[math.ceilpow2(math.max(n, 16))];
        int k = 0;
        foreach (var kv in _fruit) buffer[k++] = kv.Key;
        return k;
    }

    public bool TryEatNear(float2 position, bool plant, bool fruit, out float energy, out bool wasFruit, out int origin)
    {
        energy = 0f;
        wasFruit = false;
        origin = FruitOrigin.None;
        if (!plant && !fruit) return false;

        int cx = (int)math.floor(position.x * InvTerrainScale);
        int cz = (int)math.floor(position.y * InvTerrainScale);
        if (NoFoodAround(cx, cz) || _map == null) return false;
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int x = cx + dx, z = cz + dz;
            if (!_chunks.TryGetValue(Position2Int.Pack(x >> ChunkShift, z >> ChunkShift), out FoodChunk fc)) continue;

            int lx = x & ChunkMask;
            int lz = z & ChunkMask;
            if ((fc.Rows[lz] & (1UL << lx)) == 0UL) continue;

            long cell = Position2Int.Pack(x, z);
            bool isFruit = _fruit.Count > 0 && _fruit.ContainsKey(cell);
            if (isFruit ? !fruit : !plant) continue;
            if (!TryGetKind(cell, out FoodKind kind, out _) || kind != FoodKind.Plant) continue;
            if (!TryClaim(cell, null, 0d, out FoodClaim claim, isFruit) || !(claim.Energy > 0f)) continue;

            energy = claim.Energy;
            wasFruit = isFruit;
            origin = claim.Origin;
            NoteEaten(cell, claim.Infected);
            return true;
        }
        return false;
    }

    // The 3x3 cells of a search seen with one lookup. False at a chunk border: the search then looks cell by cell.
    private bool NoFoodAround(int cx, int cz)
    {
        int lx = cx & ChunkMask;
        int lz = cz & ChunkMask;
        if (lx == 0 || lx == ChunkMask || lz == 0 || lz == ChunkMask) return false;
        if (!_chunks.TryGetValue(Position2Int.Pack(cx >> ChunkShift, cz >> ChunkShift), out FoodChunk fc)) return true;
        return ((fc.Rows[lz - 1] | fc.Rows[lz] | fc.Rows[lz + 1]) & (7UL << (lx - 1))) == 0UL;
    }

    public bool TryEatCarrion(float2 position, out float energy)
    {
        energy = 0f;
        int cx = (int)math.floor(position.x * InvTerrainScale);
        int cz = (int)math.floor(position.y * InvTerrainScale);
        if (NoFoodAround(cx, cz) || _map == null) return false;
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int x = cx + dx, z = cz + dz;
            if (!_chunks.TryGetValue(Position2Int.Pack(x >> ChunkShift, z >> ChunkShift), out FoodChunk fc)) continue;
            if ((fc.Rows[z & ChunkMask] & (1UL << (x & ChunkMask))) == 0UL) continue;

            long cell = Position2Int.Pack(x, z);
            if (!TryGetKind(cell, out FoodKind kind, out _) || kind != FoodKind.Meat) continue;
            if (!TryClaim(cell, null, 0d, out FoodClaim claim) || !(claim.Energy > 0f)) continue;

            energy = claim.Energy;
            NoteEaten(cell, claim.Infected);
            return true;
        }
        return false;
    }

    private long _eatenCell;
    private bool _eatenInfected;

    private void NoteEaten(long cell, bool infected)
    {
        _eatenCell = cell;
        _eatenInfected = infected;
        Handled?.NoteCritter(AnchorOf(cell));
    }

    public bool TryTakeEatenPayload(out ViralPayload payload)
    {
        payload = default;
        if (!_eatenInfected) return false;
        _eatenInfected = false;
        return TryTakePayload(_eatenCell, out payload);
    }

    public bool TryPlantSeed(float2 position, int block, float energy)
        => Seeds != null && Seeds.TryPlantSeed(position, Origins.Genes, FruitOrigin.OffsetOf(block), Origins.SpeciesOf(block), energy);

    public float ReturnSeedToSoil(float2 position, float amount) => ReturnToSoil(position.x, position.y, amount);

    public void FreeOrigin(int block) => Origins.Release(block);

    public float ToxinOf(int block) => Origins.ToxinOf(block);

    public float DrawSoil(long chunkKey, float amount)
    {
        if (!(amount > 0f) || !_chunks.TryGetValue(chunkKey, out FoodChunk fc)) return 0f;
        float drawn = math.min(amount, fc.SoilEnergy);
        if (!(drawn > 0f)) return 0f;
        AddSoil(fc, -drawn);
        return drawn;
    }

    public static float2 ChunkCenter(long chunkKey)
        => new float2((Position2Int.GetX(chunkKey) << ChunkShift) * MapGenerator.TerrainScale + Size * HalfCell,
                      (Position2Int.GetY(chunkKey) << ChunkShift) * MapGenerator.TerrainScale + Size * HalfCell);

    public bool TryAddFruit(long chunkKey, int localIdx, int searchCells, int maxFood, out float nutrition)
        => TryAddFruit(chunkKey, localIdx, searchCells, maxFood, out nutrition, default, 0, 0, false, 0f, null);

    public bool TryAddFruit(long chunkKey, int localIdx, int searchCells, int maxFood, out float nutrition,
        NativeArray<TheRavine.EntitySystem.Biosphere.CellGene> genes, int geneOffset, int species, bool withOrigin, float toxin = 0f, ObjectInfo overrideObject = null)
    {
        nutrition = 0f;
        if (_map == null || FoodCount >= maxFood) return false;

        ObjectInfo placed = overrideObject != null ? overrideObject : FoodByKind(FoodKind.Plant);
        if (placed == null || !placed.IsFood || placed.FoodKind != FoodKind.Plant) return false;
        int cx = (Position2Int.GetX(chunkKey) << ChunkShift) + (localIdx & ChunkMask);
        int cz = (Position2Int.GetY(chunkKey) << ChunkShift) + localIdx / Size;

        bool hasLast = false;
        long lastKey = 0L;
        FoodChunk lastFc = null;
        ChunkData lastCd = null;

        for (int ring = 0; ring <= searchCells; ring++)
        for (int dz = -ring; dz <= ring; dz++)
        for (int dx = -ring, stride = math.abs(dz) == ring ? 1 : 2 * ring; dx <= ring; dx += stride)
        {
            int x = cx + dx, z = cz + dz;
            long key = Position2Int.Pack(x >> ChunkShift, z >> ChunkShift);
            FoodChunk fc;
            ChunkData cd;
            if (hasLast && key == lastKey)
            {
                fc = lastFc;
                cd = lastCd;
            }
            else
            {
                fc = Resolve(key, out cd);
                hasLast = true;
                lastKey = key;
                lastFc = fc;
                lastCd = cd;
            }
            if (fc == null || !AddAt(fc, cd, x, z, FoodKind.Plant, placed)) continue;

            _fruit[Position2Int.Pack(x, z)] = withOrigin ? Origins.Rent(species, genes, geneOffset, toxin) : FruitOrigin.None;
            nutrition = NutritionOf(fc, (z & ChunkMask) * Size + (x & ChunkMask), placed);
            return true;
        }
        return false;
    }

    internal MapGenerator Map => _map;

    public bool TryGetMoisture(long chunkKey, out float moisture)
    {
        if (_chunks.TryGetValue(chunkKey, out FoodChunk fc) && fc.Fertility >= 0f)
        {
            moisture = fc.Moisture;
            return true;
        }
        moisture = 0f;
        return false;
    }

    public void DryMoisture(long chunkKey, float keep)
    {
        if (_chunks.TryGetValue(chunkKey, out FoodChunk fc) && fc.Fertility >= 0f && fc.Moisture > 0f)
            fc.Moisture *= math.saturate(keep);
    }

    public bool RaiseFertility(long chunkKey, float bonus, float ceiling)
    {
        if (!_chunks.TryGetValue(chunkKey, out FoodChunk fc) || fc.Fertility < 0f) return false;
        if (!(bonus > 0f)) return true;
        float cap = math.max(ceiling, fc.Fertility);
        float next = math.min(fc.Fertility + bonus, cap);
        if (next > fc.Fertility)
        {
            fc.Fertility = next;
            if (fc.Source != null) fc.Source.EcologyDirty = true;
        }
        return true;
    }

    public bool TryGetSoil(long chunkKey, out float fertility, out float depletion, out float soilEnergy)
    {
        if (_chunks.TryGetValue(chunkKey, out FoodChunk fc) && fc.Fertility >= 0f)
        {
            fertility  = fc.Richness;
            depletion  = fc.Depletion;
            soilEnergy = fc.SoilEnergy;
            return true;
        }
        fertility  = 0f;
        depletion  = 0f;
        soilEnergy = 0f;
        return false;
    }

    public bool TryGetGround(long chunkKey, out ChunkData chunk, out float[] humus)
    {
        if (_chunks.TryGetValue(chunkKey, out FoodChunk fc) && fc.Source != null && fc.Fertility >= 0f)
        {
            chunk = fc.Source;
            humus = fc.Humus;
            return true;
        }
        chunk = null;
        humus = null;
        return false;
    }

    public bool TryMeanFertility(out float mean)
    {
        float sum = 0f;
        int count = 0;
        foreach (var kv in _chunks)
        {
            if (kv.Value.Fertility < 0f) continue;
            sum += kv.Value.Richness;
            count++;
        }
        mean = count > 0 ? sum / count : 0f;
        return count > 0;
    }

    public bool TryMeanWetness(out float mean)
    {
        mean = 0f;
        var weather = _map?.Events?.Weather;
        if (weather == null || _chunks.Count == 0) return false;
        foreach (var kv in _chunks) mean += weather.WetnessAt(ChunkCenter(kv.Key));
        mean /= _chunks.Count;
        return true;
    }

    public float NestScarcity(float2 position, int radiusChunks)
    {
        if (_map == null) return 0f;
        ref readonly var r = ref SimulationRules.Frame;

        int cx = (int)math.floor(position.x * InvTerrainScale) >> ChunkShift;
        int cz = (int)math.floor(position.y * InvTerrainScale) >> ChunkShift;
        int   count    = 0;
        float capacity = 0f;

        for (int dz = -radiusChunks; dz <= radiusChunks; dz++)
        for (int dx = -radiusChunks; dx <= radiusChunks; dx++)
        {
            var fc = Resolve(Position2Int.Pack(cx + dx, cz + dz), out ChunkData cd);
            if (fc == null) continue;
            RefreshSoil(fc, cd, in r);
            count    += fc.Count;
            capacity += PlantCapacity(fc, in r);
        }

        return capacity > 1e-3f ? 1f - math.saturate(count / capacity) : 0f;
    }

    private void RefreshSoil(FoodChunk fc, ChunkData cd, in SimulationRules.RulesFrame r)
    {
        if (fc.Altitude < 0f) fc.Altitude = ComputeAltitude(cd, AltitudeSoil);
        if (fc.Fertility >= 0f) return;
        fc.Fertility = ComputeFertility(cd, in r);
        cd.EcologyDirty = true;
    }

    private static float ComputeAltitude(ChunkData cd, in AltitudeSoil soil)
    {
        float sum = 0f;
        for (int i = 0; i < ChunkData.TerrainCells; i++) sum += soil.ShareAt(cd.HeightRaw[i]);
        return sum / ChunkData.TerrainCells;
    }

    private static float ComputeFertility(ChunkData cd, in SimulationRules.RulesFrame r)
    {
        using var scope = FertilityMarker.Auto();
        float sum = 0f;
        int total = ChunkData.TerrainCells;
        for (int i = 0; i < total; i++) sum += r.BiomeFertility(cd.BiomeMap[i]);
        return sum / total;
    }

    private float SpoilToSoil(long cell, float energy, ref float soilStored)
    {
        float2 at = CellCenter(cell);
        float stored = ReturnToSoil(at.x, at.y, energy);
        soilStored += stored;
        return stored;
    }

    private float WiltPlants(FoodChunk fc, ChunkData cd, long key, float p, in SimulationRules.RulesFrame r)
    {
        int baseX = Position2Int.GetX(key) << ChunkShift;
        int baseZ = Position2Int.GetY(key) << ChunkShift;
        float wilted = 0f;

        for (int lz = 0; lz < Size; lz++)
        {
            ulong row = fc.Rows[lz];
            while (row != 0UL)
            {
                int lx = math.tzcnt(row);
                row &= row - 1UL;
                if (RavineRandom.RangeFloat() >= p) continue;

                int  idx  = lz * Size + lx;
                long cell = Position2Int.Pack(baseX + lx, baseZ + lz);
                if (_claimCount > 0 && FindClaim(cell) >= 0) continue;
                if (!TryFindFoodObject(cd, idx, out ObjectInfo food, out _) || food.FoodKind != FoodKind.Plant) continue;

                float energy    = NutritionOf(fc, idx, food);
                float depletion = fc.Depletion;
                if (!RemoveAt(fc, cd, idx, cell, out _)) continue;
                DropPayload(cell);

                fc.Depletion = depletion;
                wilted += energy;
            }
        }
        return wilted;
    }

    private float AgeFood(FoodChunk fc, ChunkData cd, int steps, in SimulationRules.RulesFrame r)
    {
        float perStep = r.EatEnergyFood * (1f - r.FoodMinNutritionFraction) * (1f / 255f);
        float gained  = 0f;
        for (int lz = 0; lz < Size; lz++)
        {
            ulong row = fc.Rows[lz];
            while (row != 0UL)
            {
                int lx = math.tzcnt(row);
                row &= row - 1UL;
                int idx = lz * Size + lx;
                int before = fc.Maturity[idx];
                fc.Maturity[idx] = (byte)math.min(255, fc.Maturity[idx] + steps);
                int grown = fc.Maturity[idx] - before;
                if (grown == 0 || !TryFindFoodObject(cd, idx, out ObjectInfo food, out _)) continue;
                if (food.FoodKind == FoodKind.Plant) gained += grown * perStep * food.YieldMul;
                else if (food.FoodKind == FoodKind.Toxic) gained += grown * perStep * food.YieldMul * r.ToxicNutritionMul;
            }
        }
        AddFood(fc, gained);
        return gained;
    }

    public void SumEnergy(out float foodEnergy, out float corpseEnergy, out float soilEnergy)
    {
        foodEnergy   = (float)math.max(_foodTotal, 0.0);
        corpseEnergy = (float)math.max(_meatTotal, 0.0);
        soilEnergy   = (float)math.max(_soilTotal, 0.0);
    }

    public void SumEnergyScan(out float foodEnergy, out float corpseEnergy, out float soilEnergy)
    {
        foodEnergy   = 0f;
        corpseEnergy = 0f;
        soilEnergy   = 0f;

        foreach (var kv in _chunks)
        {
            var fc = kv.Value;
            soilEnergy += fc.SoilEnergy;
            var cd = fc.Source;
            if (cd == null || fc.Count == 0) continue;
            if (_map == null || !_map.TryGetChunk(kv.Key, out ChunkData live) || !ReferenceEquals(live, cd)) continue;

            for (int lz = 0; lz < Size; lz++)
            {
                ulong row = fc.Rows[lz];
                while (row != 0UL)
                {
                    int lx = math.tzcnt(row);
                    row &= row - 1UL;
                    int idx = lz * Size + lx;
                    if (!TryFood(cd, idx, out ObjectInfo food) || food.FoodKind == FoodKind.Meat) continue;
                    foodEnergy += NutritionOf(fc, idx, food);
                }
            }
        }

        foreach (var kv in _meat) corpseEnergy += kv.Value;
    }

    private void SetMeat(long cell, float value)
    {
        _meatTotal += (double)value - (_meat.TryGetValue(cell, out float old) ? old : 0f);
        _meat[cell] = value;
        MarkEcology(cell);
    }

    private bool RemoveMeat(long cell)
    {
        if (!_meat.TryRemove(cell, out float old)) return false;
        _meatTotal -= old;
        MarkEcology(cell);
        return true;
    }

    private void AddFood(FoodChunk fc, double delta)
    {
        fc.FoodEnergy += delta;
        _foodTotal    += delta;
    }

    private void AddSoil(FoodChunk fc, float delta)
    {
        if (delta > 0f)
        {
            float share = delta / SoilGrid.Cells;
            for (int i = 0; i < SoilGrid.Cells; i++) fc.Humus[i] += share;
        }
        else if (delta < 0f)
        {
            float keep = fc.SoilEnergy > 0f ? math.max(0f, 1f + delta / fc.SoilEnergy) : 0f;
            for (int i = 0; i < SoilGrid.Cells; i++) fc.Humus[i] *= keep;
            delta = fc.SoilEnergy * (keep - 1f);
        }
        Commit(fc, delta);
    }

    private void AddSoilAt(FoodChunk fc, int sub, float delta)
    {
        float before = fc.Humus[sub];
        float after = math.max(0f, before + delta);
        fc.Humus[sub] = after;
        Commit(fc, after - before);
    }

    private void Commit(FoodChunk fc, float delta)
    {
        fc.SoilEnergy += delta;
        _soilTotal    += delta;
        if (delta != 0f && fc.Source != null)
        {
            fc.Source.EcologyDirty = true;
            fc.Source.HumusVersion++;
        }
    }

    private bool TryFood(ChunkData cd, int idx, out ObjectInfo food)
        => TryFindFoodObject(cd, idx, out food, out _);

    private double ScanFood(FoodChunk fc, ChunkData cd)
    {
        double sum = 0.0;
        for (int lz = 0; lz < Size; lz++)
        {
            ulong row = fc.Rows[lz];
            while (row != 0UL)
            {
                int lx = math.tzcnt(row);
                row &= row - 1UL;
                int idx = lz * Size + lx;
                if (TryFood(cd, idx, out ObjectInfo food) && food.FoodKind != FoodKind.Meat) sum += NutritionOf(fc, idx, food);
            }
        }
        return sum;
    }

    private float TickMeat(float dt, in SimulationRules.RulesFrame r, ref float soilStored)
    {
        if (_meat.Count == 0) return 0f;
        PruneUnloaded();
        if (_meat.Count == 0) return 0f;

        float keep = math.exp(-dt / math.max(r.CorpseSpoilTau, 1e-3f));
        float min  = r.CorpseMinEnergy;

        EnsureKeyBuffer(_meat.Count);
        int n = 0;
        foreach (var kv in _meat) _pruneKeys[n++] = kv.Key;

        float spoiled = 0f;
        for (int i = 0; i < n; i++)
        {
            long cell = _pruneKeys[i];
            if (!_meat.TryGetValue(cell, out float e)) continue;
            float before = e;
            e *= keep;
            if (e >= min)
            {
                SetMeat(cell, e);
                spoiled += before - e - SpoilToSoil(cell, before - e, ref soilStored);
                continue;
            }

            float stored = SpoilToSoil(cell, before, ref soilStored);
            spoiled += before - stored;
            RemoveMeat(cell);
            RemoveSpoiledCorpse(cell);
        }
        return spoiled;
    }

    private void RemoveSpoiledCorpse(long cell)
    {
        if (!TryLocate(cell, out var fc, out var cd, out int idx, out ObjectInfo food) || food.FoodKind != FoodKind.Meat) return;

        DropPayload(cell);
        RemoveAt(fc, cd, idx, cell, out _);
    }

    public void MarkUnreachable(long cell, double until) => _unreachable[cell] = until;

    private void ExpireUnreachable(double now)
    {
        if (_unreachable.Count == 0) return;

        EnsureKeyBuffer(_unreachable.Count);
        int n = 0;
        foreach (var kv in _unreachable)
            if (kv.Value <= now) _pruneKeys[n++] = kv.Key;
        for (int i = 0; i < n; i++) _unreachable.Remove(_pruneKeys[i]);
    }

    private int FindClaim(long cell)
    {
        for (int i = 0; i < _claimCount; i++)
            if (_claims[i].Cell == cell) return i;
        return -1;
    }

    private int AddClaim()
    {
        if (_claimCount == _claims.Length) System.Array.Resize(ref _claims, _claims.Length << 1);
        return _claimCount++;
    }

    private void RemoveClaimAt(int i)
    {
        int last = --_claimCount;
        _claims[i]    = _claims[last];
        _claims[last] = default;
    }

    private void ExpireClaims(double now, double window)
    {
        for (int i = _claimCount - 1; i >= 0; i--)
            if (now - _claims[i].Time > window) RemoveClaimAt(i);
    }
}
