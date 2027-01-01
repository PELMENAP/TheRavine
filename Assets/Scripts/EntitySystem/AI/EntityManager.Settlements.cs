using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.Base;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;

public partial class EntityManager
{
    private readonly Dictionary<long, int> _regions = new(PopulationSnapshot.MaxRegions);
    private readonly int[] _frontier = new int[ChunkData.TerrainCells];
    private readonly bool[] _seen = new bool[ChunkData.TerrainCells];
    private ChunkFoodIndex _siteFood;
    private ChunkData _surveyChunk;
    private bool _regionsEnabled;
    private int _viewerCursor, _missingSites;
    private float _yield, _cold;
    public string SettlementStatus()
    {
        int rejected = 0, exhausted = 0;
        foreach (var pair in _regions)
        {
            if (pair.Value == -1) rejected++;
            if (pair.Value == -2) exhausted++;
        }
        return $"Цель +{SimulationRules.Active.ExtraCivilColonies}, регионы {(_regionsEnabled ? "вкл" : "выкл")} " +
            $"{_regions.Count}/{PopulationSnapshot.MaxRegions}, отклонено {rejected}, лимит {exhausted}, " +
            $"проб без данных {_missingSites}, чанков {_map?.LoadedChunkCount}, t={SimulationClock.TimeD:F1}";
    }

    public string SettlementDetail(ColonyState c)
    {
        int standing = 0, missing = 0;
        if (c.Sites != null)
            foreach (var site in c.Sites.Slots)
                if (site.Active) { standing += site.Standing; missing += site.Missing; }
        var p = c.Nest.Position;
        int2 cell = (int2)math.floor(p / SimulationRules.Active.SettlementRegionSize);
        string last = double.IsNaN(c.LastCoarseUpdate) ? "—" : c.LastCoarseUpdate.ToString("F1");
        return $"#{c.ColonyId} родитель {c.ParentColony}, регион {cell.x},{cell.y}, xz {p.x:F0},{p.y:F0}, " +
            $"{ViewerDistance(p):F0} м, {(c.IsFar ? "далеко" : "близко")}, шаг {last}, жителей {c.MemberCount}, " +
            $"стадия {c.Stage}, еда {c.Nest.Storage:F1}, топливо {c.Fuel:F1}, камень {c.Nest.Stone:F1}, " +
            $"построено {standing}/{standing + missing}, казна {_economy?.Holdings(WorldEconomy.AccountOf(c))}";
    }

    private static bool IsMountainRegion(MapGenerator map, float x, float z, float height)
    {
        var settings = map.Settings;
        int mountain = settings.mountainRegionIndex;
        if (settings.regions == null || mountain < 0 || mountain >= settings.regions.Length) return false;
        float relief = (height - map.Ravine.Surface(x, z)) / MapGenerator.maxTerrainHeight;
        return relief >= settings.regions[mountain].height;
    }

    // Evaluates a stop candidate using a loaded chunk when present, otherwise a cached disposable ChunkData buffer
    // so distant 20k x 20k stop placement checks real water, walls, and mountains without inserting chunks into the map.
    private bool EvaluateStopCandidate(ChunkData scratch, ref long cachedKey, ref bool hasCached, float2 xz, out float groundY)
    {
        groundY = 0f;
        if (_map == null) return true;
        if (RavineProfile.IsWall(_map.Ravine.Blend(xz.y))) return false;
        if (_map.TrySampleHeightBilinear(xz.x, xz.y, out float loaded))
        {
            groundY = loaded;
            return TransitNetwork.IsValidDryNonMountain(_map, xz);
        }
        if (_map.chunkGenerator == null || scratch == null) return true;

        long world = SiteKey(xz);
        long key = MapGenerator.WorldToChunk(world);
        if (!hasCached || key != cachedKey)
        {
            scratch.ClearObjects();
            _map.GeneratorAt(Position2Int.GetY(key)).Generate(scratch, key, 0, 1, 0, null, out _);
            cachedKey = key;
            hasCached = true;
        }
        int idx = MapGenerator.WorldToLocalIdxTerrain(world);
        float height = scratch.HeightRaw[idx];
        groundY = height;
        return !scratch.TerrainCellOccupied(idx) &&
               scratch.MoveCost[idx] != 0 &&
               !IsMountainRegion(_map, xz.x, xz.y, height) &&
               MapGenerator.AboveWater(_map.Ravine, height, xz.y, _map.WaterLevel) > 0f;
    }

    private static long SiteKey(float2 p) => Position2Int.Pack((int)math.floor(p.x), (int)math.floor(p.y));

    // At startup use a disposable generation buffer. Never insert it into the map or visit the chunk store.
    private float EvaluateSite(float2 p)
    {
        if (_map == null || _siteFood == null || _map.chunkGenerator == null) { _missingSites++; return 0; }
        long world = SiteKey(p);
        long key = MapGenerator.WorldToChunk(world);
        var data = _surveyChunk;
        if (data != null)
        {
            data.ClearObjects();
            _map.GeneratorAt(Position2Int.GetY(key)).Generate(data, key, 0, 1, 0, null, out _);
        }
        else if (!_map.TryGetChunk(key, out data)) { _missingSites++; return 0; }

        const int side = MapGenerator.TerrainSide;
        int start = MapGenerator.WorldToLocalIdxTerrain(world);
        if (data.TerrainCellOccupied(start) || data.MoveCost[start] == 0 ||
            RavineProfile.IsWall(_map.Ravine.Blend(p.y)) ||
            IsMountainRegion(_map, p.x, p.y, data.HeightRaw[start]) ||
            MapGenerator.AboveWater(_map.Ravine, data.HeightRaw[start], p.y, _map.WaterLevel) <= 0) return -1;

        var rules = SimulationRules.Active;
        System.Array.Clear(_seen, 0, _seen.Length);
        int tail = 1, food = 0, wood = 0;
        _frontier[0] = start;
        _seen[start] = true;
        float water = 0;
        float originZ = Position2Int.GetY(key) * MapGenerator.chunkSize;
        for (int head = 0; head < tail && head < rules.SettlementSurveyCells; head++)
        {
            int i = _frontier[head];
            if (data.TryGetTerrainCellObject(i, out var item))
            {
                if (_siteFood.IsSettlementFood(item.PrefabID)) food++;
                if (_siteFood.IsSettlementFuel(item.PrefabID)) wood++;
            }
            water = math.max(water, data.RiverBlend[i]);
            if (i % side > 0) Visit(i - 1);
            if (i % side < side - 1) Visit(i + 1);
            if (i >= side) Visit(i - side);
            if (i < _seen.Length - side) Visit(i + side);
        }
        if (food == 0 || tail < rules.SettlementFounders) return -1;
        float2 climate = (float2)data.Climate[start];
        _cold = math.saturate(1 - 2 * climate.x);
        _yield = math.saturate((float)food / rules.SettlementFoodTarget);
        return _yield + math.saturate((float)wood / rules.SettlementFoodTarget) + water +
            (1 - math.abs(2 * climate.x - 1)) + data.MoveCost[start] / (float)byte.MaxValue;

        void Visit(int cell)
        {
            if (_seen[cell]) return;
            _seen[cell] = true;
            float z = originZ + cell / side * MapGenerator.TerrainScale;
            if (data.MoveCost[cell] != 0 && MapGenerator.AboveWater(_map.Ravine, data.HeightRaw[cell], z, _map.WaterLevel) > 0)
                _frontier[tail++] = cell;
        }
    }

    private void SetResources(ColonyState colony, SimulationRules rules)
    {
        if (_surveyChunk != null) EvaluateSite(colony.Nest.Position);
        colony.PersistentSite = true;
        colony.Harvest = _yield;
        colony.Cold = _cold;
        colony.Fuel = rules.SettlementFuel;
        colony.Nest.Stone = rules.SettlementStone;
        colony.Nest.Storage += rules.ColonyStageStoragePerStage;
        _ledger.Flows.FoodSpawn += rules.ColonyStageStoragePerStage;
    }

    // One candidate per window. Missing terrain stays pending until the normal streaming window reaches it.
    private void ExploreRegion()
    {
        if (!_regionsEnabled || !WorldAuthority.IsAuthority || _players.Count == 0 || _map == null) return;
        var rules = SimulationRules.Active;
        if (rules.ExtraCivilColonies == 0) return;
        _viewerCursor %= _players.Count;
        int viewerIndex = _viewerCursor++;
        if (_players.BodyAt(viewerIndex)?.IsDead == true) return;
        float2 viewer = _players.PositionAt(viewerIndex);
        float size = rules.SettlementRegionSize;
        int2 cell = (int2)math.floor(viewer / size);
        long key = Position2Int.Pack(cell.x, cell.y);
        if (_regions.TryGetValue(key, out int result))
        {
            if (result != 0) return;
        }
        else if (_regions.Count >= PopulationSnapshot.MaxRegions) return;
        _regions[key] = 0;
        float2 p = ColonySites.RegionalSite(_map.Seed, cell, size, rules.MinColonySpacing);
        if (math.distance(p, _colonies[0].Nest.Position) <= rules.ExtraColonyRadius ||
            math.distance(p, _colonies.Nearest(p).Nest.Position) < rules.MinColonySpacing)
        {
            _regions[key] = -1;
            return;
        }
        if (_population.CivilPopulation + rules.SettlementFounders > maxPopulation ||
            _colonies.Count >= ColonyRegistry.MaxColonies)
        {
            _regions[key] = -2;
            return;
        }
        float score = EvaluateSite(p);
        if (score == 0) return;
        if (score < 0) { _regions[key] = -1; return; }
        var colony = AddColony(new Vector3(p.x, transform.position.y, p.y));
        _regions[key] = colony.ColonyId;
        SetResources(colony, rules);
        ServiceLocator.Services.TryGet(out ObjectSystem objects);
        float before = colony.Nest.Storage;
        ColonyDevelopment.ApplyStage(colony, ColonyDevelopment.DrawStage(rules), rules, objects != null ? objects.infoRegistry : null,
            SimulationClock.TimeD, out _);
        _ledger.Flows.FoodSpawn += colony.Nest.Storage - before;
        var template = rules.DrawFounderBuilding();
        for (int i = 0; i < rules.SettlementFounders; i++)
            SpawnEntity(_population.RandomPosition(colony), colony, FounderContext(colony, template));
        _economy?.ColonyReseeded(colony);
    }
}
