using Unity.Collections;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Critters
{
    public interface ICritterEnvironment : ISeedSite
    {
        int CopyChunkKeys(ref long[] buffer);
        bool FillLandMask(long chunkKey, NativeArray<byte> mask, NativeArray<float> heights);
        void FillFoodBlocks(long chunkKey, NativeArray<byte> plant);
        int CopyFruitCells(ref long[] buffer);
        // origin: the genome block of a fruit's cell, handed to the eater (FruitOrigin.None for anything else).
        bool TryEat(float2 position, bool plant, bool fruit, out float energy, out bool wasFruit, out int origin);
        bool TryEatCarrion(float2 position, out float energy);
        bool TryAddCorpse(float2 position, float energy);
        float ReturnToSoil(float2 position, float amount);
        // Treading and dung for bodies given as terrain cells; the same laws as for agents and the player, batched per chunk.
        void TreadBatch(NativeArray<int2> cells, NativeArray<float> speed, NativeArray<float> maxEnergy, int count, float dt,
            NativeArray<float> groundSpeed);
        float ReturnToSoilBatch(NativeArray<int2> cells, NativeArray<float> amount, int count);
    }

    public sealed class ChunkFoodCritterEnvironment : ICritterEnvironment
    {
        private readonly ChunkFoodIndex _index;

        public ChunkFoodCritterEnvironment(ChunkFoodIndex index) => _index = index;

        public ChunkFoodIndex Index => _index;

        public int CopyChunkKeys(ref long[] buffer) => _index.CopyChunkKeys(ref buffer);

        public bool FillLandMask(long chunkKey, NativeArray<byte> mask, NativeArray<float> heights)
            => _index.FillLandMask(chunkKey, mask, heights);

        public void FillFoodBlocks(long chunkKey, NativeArray<byte> plant) => _index.FillFoodBlocks(chunkKey, plant);

        public int CopyFruitCells(ref long[] buffer) => _index.CopyFruitCells(ref buffer);

        public bool TryEat(float2 position, bool plant, bool fruit, out float energy, out bool wasFruit, out int origin)
            => _index.TryEatNear(position, plant, fruit, out energy, out wasFruit, out origin);

        public bool TryEatCarrion(float2 position, out float energy) => _index.TryEatCarrion(position, out energy);

        public bool TryPlantSeed(float2 position, int block, float energy) => _index.TryPlantSeed(position, block, energy);

        public float ReturnSeedToSoil(float2 position, float amount) => _index.ReturnSeedToSoil(position, amount);

        public void FreeOrigin(int block) => _index.FreeOrigin(block);

        public bool TryAddCorpse(float2 position, float energy)
        {
            var payload = default(ViralPayload);
            return _index.TryAddCorpse(position, energy, ref payload, false);
        }

        public float ReturnToSoil(float2 position, float amount) => _index.ReturnToSoil(position.x, position.y, amount);

        public void TreadBatch(NativeArray<int2> cells, NativeArray<float> speed, NativeArray<float> maxEnergy, int count, float dt,
            NativeArray<float> groundSpeed)
            => _index.TreadBatch(cells, speed, maxEnergy, count, dt, groundSpeed);

        public float ReturnToSoilBatch(NativeArray<int2> cells, NativeArray<float> amount, int count)
            => _index.ReturnToSoilBatch(cells, amount, count);
    }
}
