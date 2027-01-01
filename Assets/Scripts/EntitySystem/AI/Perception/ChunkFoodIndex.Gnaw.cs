using Unity.Collections;
using Unity.Mathematics;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// Wood and stone: objects a critter wears down bite by bite. They are no food stock; what counts as which is ObjectInfo data.
public sealed partial class ChunkFoodIndex
{
    private const byte GnawNone = 0, GnawLivingWood = 1, GnawDeadWood = 2, GnawStone = 3;

    // Prefab id -> Gnaw* and stone size (kept beside _gnawKind so a cleared catalog cannot break an in-flight bite).
    private byte[] _gnawKind = System.Array.Empty<byte>();
    private float[] _stoneSize = System.Array.Empty<float>();

    public const int MaxTreeSpecies = 8;
    // What a grown tree seeds: its spread offspring. Prefab id of the grown tree -> tree species + 1.
    private readonly ObjectInfo[] _saplings = new ObjectInfo[MaxTreeSpecies];
    private byte[] _treeSlot = System.Array.Empty<byte>();
    private int _treeCount;

    // Gnawable objects of one chunk per 8x8 block, and the terrain cells they stand on as rows of bits.
    // Recounted when the chunk's GnawRevision changes.
    private sealed class GnawBlocks
    {
        public readonly byte[] Wood  = new byte[FoodBlocksPerChunk];
        public readonly byte[] Stone = new byte[FoodBlocksPerChunk];
        public readonly ulong[] WoodRows  = new ulong[Size];
        public readonly ulong[] StoneRows = new ulong[Size];
        public readonly int[] Seeders = new int[MaxTreeSpecies];
        public int WoodTotal;
        public int StoneTotal;
        public int Revision = -1;
        public ChunkData Source;

        public void Reset()
        {
            System.Array.Clear(Wood, 0, Wood.Length);
            System.Array.Clear(Stone, 0, Stone.Length);
            System.Array.Clear(WoodRows, 0, WoodRows.Length);
            System.Array.Clear(StoneRows, 0, StoneRows.Length);
            System.Array.Clear(Seeders, 0, Seeders.Length);
            WoodTotal = 0;
            StoneTotal = 0;
            Revision = -1;
            Source = null;
        }
    }

    private void BuildGnawTable()
    {
        _gnawKind = new byte[_registry.IdCapacity];
        _stoneSize = new float[_registry.IdCapacity];
        _treeSlot = new byte[_registry.IdCapacity];
        _treeCount = 0;
        var table = new bool[_registry.IdCapacity];
        for (int i = 0; i < _registry.Count; i++)
        {
            ObjectInfo info = _registry.GetDense(i);
            if (info == null || (uint)info.Id >= (uint)_gnawKind.Length) continue;
            byte kind = info.StoneSize > 0f ? GnawStone
                : info.WoodKind == WoodKind.Living ? GnawLivingWood
                : info.WoodKind == WoodKind.Dead ? GnawDeadWood
                : GnawNone;
            _gnawKind[info.Id] = kind;
            if (kind == GnawStone) _stoneSize[info.Id] = info.StoneSize;
            table[info.Id] = kind != GnawNone;
            if (kind == GnawLivingWood && info.BehaviourType == BehaviourType.NAL && info.EvolutionStep != null)
                _treeSlot[info.Id] = TreeSlotOf(info.EvolutionStep);
        }
        ChunkData.SetGnawTable(table);
    }

    private byte TreeSlotOf(ObjectInfo sapling)
    {
        for (int s = 0; s < _treeCount; s++)
            if (ReferenceEquals(_saplings[s], sapling)) return (byte)(s + 1);
        if (_treeCount == MaxTreeSpecies) return 0;
        _saplings[_treeCount] = sapling;
        return (byte)++_treeCount;
    }

    private byte GnawKindOf(int prefabId) => (uint)prefabId < (uint)_gnawKind.Length ? _gnawKind[prefabId] : GnawNone;

    private void RefreshGnaw(GnawBlocks blocks, ChunkData cd)
    {
        if (blocks.Revision == cd.GnawRevision && ReferenceEquals(blocks.Source, cd)) return;
        blocks.Reset();
        blocks.Source = cd;
        blocks.Revision = cd.GnawRevision;

        for (int i = 0; i < cd.Objects.Length; i++)
        {
            ObjectInstInfo info = cd.Objects[i];
            byte kind = GnawKindOf(info.PrefabID);
            if (kind == GnawNone || info.BaseLevel != 0 || (uint)info.PrimaryIdx >= (uint)ChunkData.BuildCells) continue;

            int idx = MapGenerator.TerrainIdxOfBuild(info.PrimaryIdx);
            int block = ((idx / Size) >> 3 << 3) + ((idx & ChunkMask) >> 3);
            bool stone = kind == GnawStone;
            byte[] into = stone ? blocks.Stone : blocks.Wood;
            if (into[block] < byte.MaxValue) into[block]++;
            if (stone) blocks.StoneTotal++;
            else blocks.WoodTotal++;
            int tree = _treeSlot[info.PrefabID];
            if (tree > 0) blocks.Seeders[tree - 1]++;

            ulong[] rows = stone ? blocks.StoneRows : blocks.WoodRows;
            rows[idx / Size] |= 1UL << (idx & ChunkMask);
            unsafe
            {
                for (int s = 0; s < info.SecondaryCount; s++)
                {
                    int at = MapGenerator.TerrainIdxOfBuild(info.SecondaryIdxs[s]);
                    rows[at / Size] |= 1UL << (at & ChunkMask);
                }
            }
        }
    }

    public void FillGnawBlocks(long chunkKey, NativeArray<byte> wood, NativeArray<byte> stone)
    {
        if (!_chunks.TryGetValue(chunkKey, out FoodChunk fc) || !_map.TryGetChunk(chunkKey, out ChunkData cd)
            || !ReferenceEquals(fc.Source, cd))
        {
            NativeArray<byte>.Copy(NoBlocks, wood);
            NativeArray<byte>.Copy(NoBlocks, stone);
            return;
        }

        RefreshGnaw(fc.Gnaw, cd);
        NativeArray<byte>.Copy(fc.Gnaw.Wood, wood);
        NativeArray<byte>.Copy(fc.Gnaw.Stone, stone);
    }

    private static readonly byte[] NoBlocks = new byte[FoodBlocksPerChunk];

    // One bite of a wooden object, or of a stone, in the 3x3 terrain cells around the position.
    // The same law for every object: a colony building of wood wears like a tree.
    // share is the part of a full bite that came off: the more a living tree is wounded, the harder its wood.
    public bool TryGnaw(float2 position, bool stone, out float share, out bool removed, int bites = 1)
    {
        share = 0f;
        removed = false;
        if (_map == null) return false;

        int cx = (int)math.floor(position.x * InvTerrainScale);
        int cz = (int)math.floor(position.y * InvTerrainScale);
        // Neighbour cells mostly share a chunk: it is looked up once per run of them.
        long runKey = long.MinValue;
        FoodChunk fc = null;
        ChunkData cd = null;
        bool stocked = false;
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int x = cx + dx, z = cz + dz;
            long key = Position2Int.Pack(x >> ChunkShift, z >> ChunkShift);
            if (key != runKey)
            {
                runKey = key;
                stocked = _chunks.TryGetValue(key, out fc) && _map.TryGetChunk(key, out cd) && ReferenceEquals(fc.Source, cd);
                if (stocked)
                {
                    RefreshGnaw(fc.Gnaw, cd);
                    stocked = (stone ? fc.Gnaw.StoneTotal : fc.Gnaw.WoodTotal) > 0;
                }
            }
            if (!stocked) continue;

            ulong[] rows = stone ? fc.Gnaw.StoneRows : fc.Gnaw.WoodRows;
            if ((rows[z & ChunkMask] & (1UL << (x & ChunkMask))) == 0UL) continue;

            int idx = (z & ChunkMask) * Size + (x & ChunkMask);
            for (int sub = 0; sub < MapGenerator.BuildPerTerrain; sub++)
            {
                if (!cd.TryGetObject(MapGenerator.BuildOfTerrain(idx, sub), out ObjectInstInfo info)) continue;
                byte kind = GnawKindOf(info.PrefabID);
                if (kind == GnawNone || (kind == GnawStone) != stone) continue;
                if (Bite(fc, cd, key, in info, kind, bites, out share, out removed)) return true;
            }
        }
        return false;
    }

    private bool Bite(FoodChunk fc, ChunkData cd, long key, in ObjectInstInfo info, byte kind, int bites, out float share, out bool removed)
    {
        share = 0f;
        removed = false;
        ref readonly var p = ref SimulationRules.Frame.Critters;
        double now = SimulationClock.TimeD;
        bool living = kind == GnawLivingWood;
        float wear = cd.WearOf(info.PrimaryIdx, living ? p.WoodHeal : 0f, now);
        // Already worn out and on its way out through the command buffer: nothing left to bite.
        if (wear >= 1f)
        {
            Remove(key, in info);
            return false;
        }

        share = living ? 1f - p.WoodDefence * wear : 1f;
        float portion = kind == GnawStone ? p.StoneBitePortion
            : kind == GnawDeadWood ? p.WoodBitePortion * p.DeadWoodWearMul
            : p.WoodBitePortion;
        wear += portion * share * bites;
        cd.SetWear(info.PrimaryIdx, wear, now);

        if (kind == GnawStone) Weather(fc, cd, _stoneSize[info.PrefabID] * bites, in p);
        // Float sums of the portion fall just short of 1.
        if (wear < 1f - 1e-4f) return true;

        cd.SetWear(info.PrimaryIdx, 1f, now);
        removed = true;
        Remove(key, in info);
        return true;
    }

    // Ground stone becomes minerals of the soil: the chunk grows richer, never past the ceiling.
    private void Weather(FoodChunk fc, ChunkData cd, float stoneSize, in TheRavine.EntitySystem.Critters.CritterParams p)
    {
        if (fc.Fertility < 0f) fc.Fertility = ComputeFertility(cd, in SimulationRules.Frame);
        float raised = math.min(fc.Fertility + p.StoneFertility * stoneSize, p.StoneFertilityCeiling);
        fc.Fertility = math.max(fc.Fertility, raised);
        cd.EcologyDirty = true;
    }

    // Through the world command path, so that clients and saves see it.
    private void Remove(long chunkKey, in ObjectInstInfo info)
    {
        long position = MapGenerator.BuildIdxToWorld(chunkKey, info.PrimaryIdx);
        var command = new WorldCommand
        {
            Kind = WorldCommand.Remove,
            Pos = position,
            PrefabId = info.PrefabID,
            ExpectedPrefabId = info.PrefabID,
        };
        WorldCommandBuffer commands = _map.Commands;
        if (commands == null) _map.ApplyImmediate(in command);
        else if (!commands.HasPendingRemove(position)) commands.Push(in command);
    }
}
