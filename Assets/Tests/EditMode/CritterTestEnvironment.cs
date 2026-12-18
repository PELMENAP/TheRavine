using Unity.Collections;
using Unity.Mathematics;
using TheRavine.EntitySystem.Biosphere;
using TheRavine.EntitySystem.Critters;
using TheRavine.EntityControl.Virology;
using TheRavine.Extensions;

public sealed class CritterTestEnvironment : ICritterEnvironment
{
    public const float Nutrition = 10f;
    public const float SoilFraction = 0.5f;

    public float Food;
    public float Corpses;
    public float Soil;
    public int PlantBlockCount = 4;
    public long[] Keys = { Position2Int.Pack(0, 0) };
    // Cells from this column of a chunk on are water.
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

    // >= 0: what is eaten is a fruit and hands its eater this origin block.
    public int FruitOriginBlock = -1;
    public bool PlantAccepts = true;
    public int  Planted;
    public float PlantedEnergy;
    public int  Freed;
    public int  LastPlantedBlock = -1;

    // True: the plant shows on the food map but nothing can be picked up (a body must find another food).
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

    // The toxin dose a fruit's origin block carries.
    public float FruitToxin;
    public float ToxinOf(int block) => block >= 0 ? FruitToxin : 0f;

    // A strain the next food or corpse eaten hands over; set it to a rented payload and the eater takes it.
    public ViralPayload EatenStrain;
    public bool TryTakeEatenPayload(out ViralPayload payload)
    {
        payload = EatenStrain;
        bool has = payload.Codons != null;
        EatenStrain = default;
        return has;
    }

    // The corpse the last death left, with the strain it kept.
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

    // Grazing: every queued ask answers on the next TakeGrazeResults with this energy and dose; the energy counts as in transit meanwhile.
    public float GrazeEnergy;
    public float GrazeDose;
    public int GrazeAsks;
    private readonly System.Collections.Generic.List<GrazeResult> _grazes = new();
    public float GrazeInTransit { get; private set; }

    // The energy of the cells: a graze takes it from here and the critters hold it afterwards.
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

    // A nest every body may raid: what is left of the storage is taken in bites.
    public float RaidStorage;
    public float RaidBite = 5f;
    public float TryRaidNest(float2 position)
    {
        float take = System.Math.Min(RaidStorage, RaidBite);
        RaidStorage -= take;
        return take;
    }

    // The danger of the nests at a chunk's blocks, and the flight marks the system sent.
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

    public void TreadBatch(NativeArray<int2> cells, NativeArray<float> speed, NativeArray<float> maxEnergy, int count, float dt,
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
