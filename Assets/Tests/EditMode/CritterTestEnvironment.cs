using Unity.Collections;
using Unity.Mathematics;
using TheRavine.EntitySystem.Biosphere;
using TheRavine.EntitySystem.Critters;
using TheRavine.EntityControl.Virology;
using TheRavine.Extensions;

public sealed class FixedObservers : ICritterObserverSource
{
    private readonly float2[] _at;
    public FixedObservers(params float2[] at) => _at = at;

    public int ObserverCount => _at.Length;

    public int CollectObservers(NativeArray<float2> buffer, int max)
    {
        int n = math.min(_at.Length, max);
        for (int i = 0; i < n; i++) buffer[i] = _at[i];
        return n;
    }
}

public sealed class CritterTestEnvironment : ICritterEnvironment
{
    public const float Nutrition = 10f;
    public const float SoilFraction = 0.5f;

    public float Food;
    public float Corpses;
    public float Soil;
    public int PlantBlockCount = 4;
    public long[] Keys = { Position2Int.Pack(0, 0) };
    public int WaterFromX = int.MaxValue;

    public static long[] ChunkBlock(int side)
    {
        var keys = new long[side * side];
        for (int i = 0; i < keys.Length; i++) keys[i] = Position2Int.Pack(i % side, i / side);
        return keys;
    }

    public int CopyChunkKeys(ref long[] buffer)
    {
        if (buffer.Length < Keys.Length) buffer = new long[Keys.Length];
        for (int i = 0; i < Keys.Length; i++) buffer[i] = Keys[i];
        return Keys.Length;
    }

    public bool FillLandMask(long chunkKey, NativeArray<byte> mask, NativeArray<float> heights)
    {
        for (int i = 0; i < mask.Length; i++) { mask[i] = (byte)((i & 63) < WaterFromX ? 1 : 0); heights[i] = 1f; }
        return true;
    }

    public void FillFoodBlocks(long chunkKey, NativeArray<byte> plant)
    {
        byte value = Food >= Nutrition ? (byte)PlantBlockCount : (byte)0;
        for (int i = 0; i < plant.Length; i++) plant[i] = value;
    }

    public int CopyFruitCells(ref long[] buffer) => 0;

    public int LeftObject;
    public int LeftAmount;

    public bool TryLeaveObject(float2 position, int objectId, int amount)
    {
        LeftObject = objectId;
        LeftAmount += amount;
        return true;
    }

    public int FruitOriginBlock = -1;
    public bool PlantAccepts = true;
    public int  Planted;
    public float PlantedEnergy;
    public int  Freed;
    public int  LastPlantedBlock = -1;

    public bool EatBlocked;

    public bool TryEat(float2 position, bool plant, bool fruit, out float energy, out bool wasFruit, out int origin)
    {
        energy = 0f;
        if (EatBlocked) { wasFruit = false; origin = FruitOrigin.None; return false; }
        wasFruit = false;
        origin = FruitOrigin.None;
        bool asFruit = FruitOriginBlock >= 0;
        if (asFruit ? !fruit : !plant) return false;
        if (Food < Nutrition) return false;
        Food -= Nutrition;
        energy = Nutrition;
        wasFruit = asFruit;
        origin = FruitOriginBlock;
        return true;
    }

    public bool TryEatCarrion(float2 position, out float energy)
    {
        energy = System.Math.Min(Corpses, 5f);
        if (!(energy > 0f)) return false;
        Corpses -= energy;
        return true;
    }

    public bool TryPlantSeed(float2 position, int block, float energy)
    {
        if (!PlantAccepts) return false;
        Planted++;
        PlantedEnergy += energy;
        LastPlantedBlock = block;
        return true;
    }

    public float ReturnSeedToSoil(float2 position, float amount)
    {
        float stored = amount * SoilFraction;
        Soil += stored;
        return stored;
    }

    public void FreeOrigin(int block) => Freed++;

    public float FruitToxin;
    public float ToxinOf(int block) => block >= 0 ? FruitToxin : 0f;

    public ViralPayload EatenStrain;
    public bool TryTakeEatenPayload(out ViralPayload payload)
    {
        payload = EatenStrain;
        bool has = payload.Codons != null;
        EatenStrain = default;
        return has;
    }

    public ViralPayload CorpseStrain;
    public bool CorpseCarriesStrain;
    public bool TryAddCorpse(float2 position, float energy, ref ViralPayload payload, bool hasPayload)
    {
        if (energy <= 1f)
        {
            ViralPayloadPool.Release(ref payload);
            return false;
        }
        Corpses += energy;
        CorpseCarriesStrain = hasPayload;
        if (hasPayload)
        {
            ViralPayloadPool.Release(ref CorpseStrain);
            CorpseStrain = payload;
            payload = default;
        }
        return true;
    }

    public float GrazeEnergy;
    public float GrazeDose;
    public int GrazeAsks;
    private readonly System.Collections.Generic.List<GrazeResult> _grazes = new();
    public float GrazeInTransit { get; private set; }

    public float CellStock = 1000f;

    public bool TryQueueGraze(float2 position, long critter)
    {
        GrazeAsks++;
        CellStock -= GrazeEnergy;
        _grazes.Add(new GrazeResult { Critter = critter, Energy = GrazeEnergy, Dose = GrazeDose, Position = position });
        GrazeInTransit += GrazeEnergy;
        return true;
    }

    public int TakeGrazeResults(ref GrazeResult[] buffer)
    {
        int n = _grazes.Count;
        if (buffer == null || buffer.Length < n) buffer = new GrazeResult[System.Math.Max(n, 16)];
        for (int i = 0; i < n; i++) buffer[i] = _grazes[i];
        _grazes.Clear();
        GrazeInTransit = 0f;
        return n;
    }

    public bool TryGnaw(float2 position, bool stone, out float share, out bool removed, int bites)
    {
        share = 0f;
        removed = false;
        return false;
    }

    public void FillGnawBlocks(long chunkKey, NativeArray<byte> wood, NativeArray<byte> stone)
    {
        for (int i = 0; i < wood.Length; i++) { wood[i] = 0; stone[i] = 0; }
    }

    public bool FillReachRows(long chunkKey, NativeArray<ulong> food, NativeArray<ulong> wood, NativeArray<ulong> stone) => false;

    public int CopyNests(ref NativeArray<float3> nests) => -1;

    public float RaidStorage;
    public float RaidBite = 5f;
    public float TryRaidNest(float2 position, int bites)
    {
        float take = System.Math.Min(RaidStorage, RaidBite * bites);
        RaidStorage -= take;
        return take;
    }

    public float Danger;
    public int FlightMarks;
    public float FlightDt;
    public bool FillDanger(long chunkKey, NativeArray<float> blocks)
    {
        for (int i = 0; i < blocks.Length; i++) blocks[i] = Danger;
        return Danger > 0f;
    }

    public void MarkFlight(NativeArray<float2> positions, int count, float dt)
    {
        FlightMarks += count;
        FlightDt = dt;
    }

    public bool TryAddCorpse(float2 position, float energy)
    {
        if (energy <= 1f) return false;
        Corpses += energy;
        return true;
    }

    public void TreadBatch(NativeArray<int2> cells, NativeArray<float> speed, NativeArray<float> maxEnergy, NativeArray<float> seconds, int count,
        NativeArray<float> groundSpeed)
    {
        for (int i = 0; i < count; i++) groundSpeed[i] = 1f;
    }

    public float ReturnToSoilBatch(NativeArray<int2> cells, NativeArray<float> amount, int count)
    {
        float stored = 0f;
        for (int i = 0; i < count; i++) stored += amount[i] * SoilFraction;
        Soil += stored;
        return stored;
    }

    public float ReturnToSoil(float2 position, float amount)
    {
        float stored = amount * SoilFraction;
        Soil += stored;
        return stored;
    }
}
