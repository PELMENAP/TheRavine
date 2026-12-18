using Unity.Collections;
using Unity.Mathematics;
using TheRavine.EntitySystem.Critters;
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

    public bool TryEat(float2 position, bool plant, bool fruit, out float energy, out bool wasFruit, out int origin)
    {
        energy = 0f;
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
