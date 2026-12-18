using Unity.Collections;
using Unity.Mathematics;
using TheRavine.EntitySystem.Biosphere;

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
        // A corpse that keeps the strain of the body that died: the payload goes to the food index, or back to the pool when no corpse can be made.
        bool TryAddCorpse(float2 position, float energy, ref ViralPayload payload, bool hasPayload);
        // The strain on the food the last TryEat / TryEatCarrion took; the eater owns it from here.
        bool TryTakeEatenPayload(out ViralPayload payload);
        float ReturnToSoil(float2 position, float amount);
        // Treading and dung for bodies given as terrain cells; the same laws as for agents and the player, batched per chunk.
        void TreadBatch(NativeArray<int2> cells, NativeArray<float> speed, NativeArray<float> maxEnergy, int count, float dt,
            NativeArray<float> groundSpeed);
        float ReturnToSoilBatch(NativeArray<int2> cells, NativeArray<float> amount, int count);
        // Grazing: the request joins the biosphere queue of the next tick; results come back later by the critter's stable id.
        bool TryQueueGraze(float2 position, long critter);
        int TakeGrazeResults(ref GrazeResult[] buffer);
        float GrazeInTransit { get; }
        // Nest storage taken by a body standing inside a nest that is not its own (a critter has none); the colony books the loss.
        float TryRaidNest(float2 position);
        // Danger the nests record at a chunk's 8x8 blocks (the strongest of the nests whose field covers the block); false when none does.
        bool FillDanger(long chunkKey, NativeArray<float> blocks);
        // Flight marks, batched per tick: every position that fled, marked in every nest whose field covers it.
        void MarkFlight(NativeArray<float2> positions, int count, float dt);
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

        public bool TryAddCorpse(float2 position, float energy, ref ViralPayload payload, bool hasPayload)
            => _index.TryAddCorpse(position, energy, ref payload, hasPayload);

        public bool TryTakeEatenPayload(out ViralPayload payload) => _index.TryTakeEatenPayload(out payload);

        public ColonyRegistry Colonies { get; set; }

        public float TryRaidNest(float2 position)
        {
            var owner = Colonies?.NestAt(position);
            return owner == null ? 0f : NestRaid.Bite(owner, -1, position, in SimulationRules.Frame);
        }

        public bool FillDanger(long chunkKey, NativeArray<float> blocks)
        {
            var colonies = Colonies;
            if (colonies == null || colonies.Count == 0) return false;

            float2 origin = ChunkFoodIndex.ChunkCenter(chunkKey) - new float2(ChunkHalf, ChunkHalf);
            bool any = false;
            for (int b = 0; b < blocks.Length; b++) blocks[b] = 0f;
            for (int c = 0; c < colonies.Count; c++)
            {
                var view = colonies[c].Nest.View;
                if (!view.Covers(origin, ChunkHalf * 2f)) continue;
                for (int b = 0; b < blocks.Length; b++)
                {
                    float2 at = origin + new float2(((b & 7) + 0.5f) * BlockUnits, ((b >> 3) + 0.5f) * BlockUnits);
                    float v = view.FieldAt(ColonyChannel.Danger, at);
                    if (v > blocks[b]) blocks[b] = v;
                }
                any = true;
            }
            return any;
        }

        public void MarkFlight(NativeArray<float2> positions, int count, float dt)
        {
            var colonies = Colonies;
            if (colonies == null) return;
            ref readonly var r = ref SimulationRules.Frame;
            for (int k = 0; k < count; k++)
            {
                for (int c = 0; c < colonies.Count; c++)
                {
                    var nest = colonies[c].Nest;
                    if (nest.View.TryIndex(positions[k], out _)) ColonyMarks.Flight(nest, positions[k], dt, in r);
                }
            }
        }

        private const float BlockUnits = 8f * TheRavine.Generator.MapGenerator.TerrainScale;
        private const float ChunkHalf = 32f * TheRavine.Generator.MapGenerator.TerrainScale;

        public float ReturnToSoil(float2 position, float amount) => _index.ReturnToSoil(position.x, position.y, amount);

        public void TreadBatch(NativeArray<int2> cells, NativeArray<float> speed, NativeArray<float> maxEnergy, int count, float dt,
            NativeArray<float> groundSpeed)
            => _index.TreadBatch(cells, speed, maxEnergy, count, dt, groundSpeed);

        public float ReturnToSoilBatch(NativeArray<int2> cells, NativeArray<float> amount, int count)
            => _index.ReturnToSoilBatch(cells, amount, count);

        public float ToxinOf(int block) => _index.ToxinOf(block);

        public bool TryQueueGraze(float2 position, long critter) => _index.Grazing != null && _index.Grazing.TryQueueGraze(position, critter);

        public int TakeGrazeResults(ref GrazeResult[] buffer) => _index.Grazing != null ? _index.Grazing.TakeGrazeResults(ref buffer) : 0;

        public float GrazeInTransit => _index.Grazing != null ? _index.Grazing.GrazeInTransit : 0f;
    }
}
