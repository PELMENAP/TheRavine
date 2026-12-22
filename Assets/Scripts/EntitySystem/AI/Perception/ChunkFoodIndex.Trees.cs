using Unity.Mathematics;
using TheRavine.Extensions;
using TheRavine.Generator;

// The seed bank of trees: grown trees shed seeds into the soil of their chunk, wind brings a few from elsewhere, and wet soil wakes them.
// Nothing eats the bank, so a forest eaten to the last tree can return.
public sealed partial class ChunkFoodIndex
{
    public int TreeSpeciesCount => _treeCount;
    public long TreeSprouts { get; private set; }

    public float TreeSeedsIn(long chunkKey, int species) => _chunks.TryGetValue(chunkKey, out FoodChunk fc) ? fc.TreeSeeds[species] : 0f;

    // Wooden objects over all indexed chunks, as counted by the last gnaw refresh.
    public int CountTrees()
    {
        int trees = 0;
        foreach (var kv in _chunks) trees += kv.Value.Gnaw.WoodTotal;
        return trees;
    }

    // One ecology step of every indexed chunk. season is SeasonClock.Value.
    public void GrowTrees(float dt, float season = 0f)
    {
        ref readonly var r = ref SimulationRules.Frame;
        if (_map == null || !r.TreeSeedsEnabled || !(dt > 0f)) return;
        if (!_foodTableBuilt) BuildFoodTable();
        if (_treeCount == 0) return;

        using var scope = TreesMarker.Auto();
        var weather = _map.Events?.Weather;
        RefreshEcologyKeys();
        for (int k = 0; k < _ecologyKeyCount; k++)
        {
            long key = _ecologyKeys[k];
            GrowTreesIn(key, weather != null ? weather.WetnessAt(ChunkCenter(key)) : 0f, dt, season);
        }
    }

    // The chance of every seed to wake is proportional to the wetness, the fertility and the free room of the chunk.
    public void GrowTreesIn(long key, float wetness, float dt, float season)
    {
        ref readonly var r = ref SimulationRules.Frame;
        if (!_chunks.TryGetValue(key, out FoodChunk fc) || fc.Fertility < 0f || !_map.TryGetChunk(key, out ChunkData cd)
            || !ReferenceEquals(fc.Source, cd)) return;

        RefreshGnaw(fc.Gnaw, cd);
        float keep = r.TreeSeedHalfLife > 0f ? math.exp2(-dt / r.TreeSeedHalfLife) : 1f;
        float room = math.saturate(1f - fc.Gnaw.WoodTotal / math.max(r.TreeChunkCapacity * fc.Fertility, 1e-3f));
        float wake = math.saturate(r.TreeGermination * math.saturate(wetness) * fc.Fertility * room * SeasonRate(season, in r) * dt);
        for (int s = 0; s < _treeCount; s++)
        {
            float before = fc.TreeSeeds[s];
            float seeds = math.min(before * keep + (fc.Gnaw.Seeders[s] * r.TreeSeedRate + r.TreeSeedImmigration) * dt, r.TreeSeedCapacity);
            fc.TreeSprouts[s] = math.min(fc.TreeSprouts[s] + seeds * wake, math.max(seeds, 1f));
            while (fc.TreeSprouts[s] >= 1f && seeds >= 1f)
            {
                fc.TreeSprouts[s] -= 1f;
                seeds -= 1f;
                if (SproutTree(cd, key, _saplings[s], in r)) TreeSprouts++;
            }
            fc.TreeSeeds[s] = seeds;
            if ((int)seeds != (int)before) cd.EcologyDirty = true;
        }
    }

    // A seed that wakes on water, under another object or on trodden ground is lost.
    private bool SproutTree(ChunkData cd, long key, ObjectInfo sapling, in SimulationRules.RulesFrame r)
    {
        int idx = RavineRandom.RangeInt(0, ChunkData.TerrainCells);
        if (RavineRandom.RangeFloat() < cd.CompactionAt(SoilGrid.OfCellIndex(idx)) * r.CompactionFertilityLoss) return false;

        int x = (Position2Int.GetX(key) << ChunkShift) + (idx & ChunkMask);
        int z = (Position2Int.GetY(key) << ChunkShift) + idx / Size;
        return TryStand(cd, x, z, sapling, sapling.DefaultAmount);
    }

    private static float SeasonRate(float season, in SimulationRules.RulesFrame r)
        => math.max(math.lerp(r.FoodGrowthWinter, r.FoodGrowthSummer, math.saturate(0.5f * season + 0.5f)), 0f);

    private void CaptureSeeds(FoodChunk fc, ChunkEcology ecology)
    {
        if (_treeCount == 0) return;
        ecology.TreeSeeds = new TreeSeedCount[_treeCount];
        for (int s = 0; s < _treeCount; s++) ecology.TreeSeeds[s] = new TreeSeedCount { Sapling = _saplings[s].Id, Seeds = fc.TreeSeeds[s] };
    }

    private void RestoreSeeds(FoodChunk fc, ChunkEcology ecology)
    {
        if (ecology.TreeSeeds == null) return;
        foreach (var saved in ecology.TreeSeeds)
            for (int s = 0; s < _treeCount; s++)
                if (_saplings[s].Id == saved.Sapling) fc.TreeSeeds[s] = math.min(saved.Seeds, SimulationRules.Frame.TreeSeedCapacity);
    }
}
