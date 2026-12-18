using Unity.Collections;
using Unity.Mathematics;

namespace TheRavine.EntitySystem.Critters
{
    public interface ICritterEnvironment
    {
        int CopyChunkKeys(ref long[] buffer);
        bool FillLandMask(long chunkKey, NativeArray<byte> mask, NativeArray<float> heights);
        void FillFoodBlocks(long chunkKey, NativeArray<byte> plant);
        int CopyFruitCells(ref long[] buffer);
        bool TryEat(float2 position, bool plant, bool fruit, out float energy, out bool wasFruit);
        bool TryAddCorpse(float2 position, float energy);
        float ReturnToSoil(float2 position, float amount);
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

        public bool TryEat(float2 position, bool plant, bool fruit, out float energy, out bool wasFruit)
            => _index.TryEatNear(position, plant, fruit, out energy, out wasFruit);

        public bool TryAddCorpse(float2 position, float energy)
        {
            var payload = default(ViralPayload);
            return _index.TryAddCorpse(position, energy, ref payload, false);
        }

        public float ReturnToSoil(float2 position, float amount) => _index.ReturnToSoil(position.x, position.y, amount);
    }
}
