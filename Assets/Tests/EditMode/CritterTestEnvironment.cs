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
    public readonly long[] Keys = { Position2Int.Pack(0, 0) };

    public int CopyChunkKeys(ref long[] buffer)
    {
        if (buffer.Length < Keys.Length) buffer = new long[Keys.Length];
        for (int i = 0; i < Keys.Length; i++) buffer[i] = Keys[i];
        return Keys.Length;
    }

    public bool FillLandMask(long chunkKey, NativeArray<byte> mask, NativeArray<float> heights)
    {
        for (int i = 0; i < mask.Length; i++) { mask[i] = 1; heights[i] = 1f; }
        return true;
    }

    public void FillFoodBlocks(long chunkKey, NativeArray<byte> plant)
    {
        byte value = Food >= Nutrition ? (byte)PlantBlockCount : (byte)0;
        for (int i = 0; i < plant.Length; i++) plant[i] = value;
    }

    public int CopyFruitCells(ref long[] buffer) => 0;

    public bool TryEat(float2 position, bool plant, bool fruit, out float energy, out bool wasFruit)
    {
        energy = 0f;
        wasFruit = false;
        if (!plant || Food < Nutrition) return false;
        Food -= Nutrition;
        energy = Nutrition;
        return true;
    }

    public bool TryAddCorpse(float2 position, float energy)
    {
        if (energy <= 1f) return false;
        Corpses += energy;
        return true;
    }

    public float ReturnToSoil(float2 position, float amount)
    {
        float stored = amount * SoilFraction;
        Soil += stored;
        return stored;
    }
}
