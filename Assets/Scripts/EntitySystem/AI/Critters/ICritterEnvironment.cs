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
        bool TryEat(float2 position, bool plant, bool fruit, out float energy, out bool wasFruit, out int origin);
        bool TryEatCarrion(float2 position, out float energy);
        // Wears the nearest wooden object, or stone, by this many bites; removed is set when they wore it out,
        // share is the part of a full bite that came off.
        bool TryGnaw(float2 position, bool stone, out float share, out bool removed, int bites);
        void FillGnawBlocks(long chunkKey, NativeArray<byte> wood, NativeArray<byte> stone);
        // The cells with food, wood and stone as 64 rows of bits. False when the source keeps no rows: a bite is then tried anywhere.
        bool FillReachRows(long chunkKey, NativeArray<ulong> food, NativeArray<ulong> wood, NativeArray<ulong> stone);
        // Nests that can be raided: xy is the centre, z the squared radius. Below zero when a raid is to be tried anywhere.
        int CopyNests(ref NativeArray<float3> nests);
        bool TryAddCorpse(float2 position, float energy);
        bool TryAddCorpse(float2 position, float energy, ref ViralPayload payload, bool hasPayload);
        // Puts a lasting part of a body on free ground near it; an environment without objects keeps none.
        bool TryLeaveObject(float2 position, int objectId, int amount) => false;
        bool TryTakeEatenPayload(out ViralPayload payload);
        float ReturnToSoil(float2 position, float amount);
        void TreadBatch(NativeArray<int2> cells, NativeArray<float> speed, NativeArray<float> maxEnergy, NativeArray<float> seconds, int count,
            NativeArray<float> groundSpeed);
        float ReturnToSoilBatch(NativeArray<int2> cells, NativeArray<float> amount, int count);
        bool TryQueueGraze(float2 position, long critter);
        int TakeGrazeResults(ref GrazeResult[] buffer);
        float GrazeInTransit { get; }
        float TryRaidNest(float2 position, int bites);
        bool FillDanger(long chunkKey, NativeArray<float> blocks);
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

        public bool TryGnaw(float2 position, bool stone, out float share, out bool removed, int bites)
            => _index.TryGnaw(position, stone, out share, out removed, bites);

        public void FillGnawBlocks(long chunkKey, NativeArray<byte> wood, NativeArray<byte> stone)
            => _index.FillGnawBlocks(chunkKey, wood, stone);

        public bool FillReachRows(long chunkKey, NativeArray<ulong> food, NativeArray<ulong> wood, NativeArray<ulong> stone)
        {
            _index.FillReachRows(chunkKey, food, wood, stone);
            return true;
        }

        public int CopyNests(ref NativeArray<float3> nests)
        {
            var colonies = Colonies;
            if (colonies == null || !(SimulationRules.Frame.NestRaidPortion > 0f)) return 0;

            if (nests.Length < colonies.Count)
            {
                nests.Dispose();
                nests = new NativeArray<float3>(math.ceilpow2(colonies.Count), Allocator.Persistent);
            }
            int n = 0;
            for (int c = 0; c < colonies.Count; c++)
            {
                if (colonies[c].IsWild) continue;
                var nest = colonies[c].Nest;
                nests[n++] = new float3(nest.Position, nest.Radius * nest.Radius);
            }
            return n;
        }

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

        public bool TryLeaveObject(float2 position, int objectId, int amount) => _index.TryLeaveObject(position, objectId, amount);

        public bool TryTakeEatenPayload(out ViralPayload payload) => _index.TryTakeEatenPayload(out payload);

        public ColonyRegistry Colonies { get; set; }

        public CaravanTrade Caravans { get; set; }

        // A nest or the food of a caravan: a wild mouth raids both by one law.
        public float TryRaidNest(float2 position, int bites)
        {
            var owner = Colonies?.NestAt(position);
            float taken = owner == null ? 0f : NestRaid.Bite(owner, -1, position, in SimulationRules.Frame, bites);
            if (taken > 0f || Caravans == null) return taken;
            return Caravans.Bite(position, -1, 0, SimulationRules.Frame.NestRaidPortion * bites);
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

        public void TreadBatch(NativeArray<int2> cells, NativeArray<float> speed, NativeArray<float> maxEnergy, NativeArray<float> seconds, int count,
            NativeArray<float> groundSpeed)
            => _index.TreadBatch(cells, speed, maxEnergy, seconds, count, groundSpeed);

        public float ReturnToSoilBatch(NativeArray<int2> cells, NativeArray<float> amount, int count)
            => _index.ReturnToSoilBatch(cells, amount, count);

        public float ToxinOf(int block) => _index.ToxinOf(block);

        public bool TryQueueGraze(float2 position, long critter) => _index.Grazing != null && _index.Grazing.TryQueueGraze(position, critter);

        public int TakeGrazeResults(ref GrazeResult[] buffer) => _index.Grazing != null ? _index.Grazing.TakeGrazeResults(ref buffer) : 0;

        public float GrazeInTransit => _index.Grazing != null ? _index.Grazing.GrazeInTransit : 0f;
    }
}
