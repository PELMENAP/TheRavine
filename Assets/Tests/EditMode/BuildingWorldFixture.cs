using System.Collections.Generic;
using NUnit.Framework;
using System.Reflection;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using Unity.Mathematics;
using UnityEngine;

// A bare map with one chunk, a registry that knows the building material and a colony with a site board.
public abstract class BuildingWorldFixture
{
    protected const int Material = 40;
    protected const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    protected SimulationRules Rules;
    protected GameObject Go;
    protected MapGenerator Map;
    protected ObjectInfoRegistry Registry;
    protected ColonyRegistry Colonies;
    protected ColonyState Colony;
    protected readonly long Anchor = Position2Int.Pack(20, 20);
    protected readonly float2 Self = new(20, 20);

    private LongDictionary<ChunkData> _chunks;
    private ChunkData _chunk;
    private long _key;
    private readonly List<ObjectInfo> _infos = new();

    protected void Build(bool enabled = true)
    {
        Rules = TestRules.Bind();
        SetRule("buildingsEnabled", enabled);
        SimulationRules.Bind(Rules);

        Go = new GameObject("building world");
        Map = Go.AddComponent<MapGenerator>();
        typeof(MapGenerator).GetField("chunkGenerationSettings", Private).SetValue(Map, new ChunkGenerationSettings());
        _chunks = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", Private).GetValue(Map);
        _key = Position2Int.Pack(0, 0);
        _chunk = new ChunkData();
        typeof(ChunkData).GetProperty("DetailLevel").SetValue(_chunk, (byte)0);
        _chunks[_key] = _chunk;

        Registry = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        var info = BlueprintFixtures.MakeObject(Material);
        _infos.Add(info);
        Registry.objectInfos.Add(info);
        Registry.Rebuild();

        Colonies = new ColonyRegistry();
        Colony = Colonies.Add(Self, null, 4);
    }

    protected void Release()
    {
        Colonies?.Dispose();
        _chunks.TryRemove(_key, out _);
        _chunk.Dispose();
        Object.DestroyImmediate(Go);
        foreach (var info in _infos) BlueprintFixtures.Destroy(info);
        Object.DestroyImmediate(Registry);
        TestRules.Release(Rules);
    }

    protected void SetRule(string field, object value)
    {
        typeof(SimulationRules).GetField(field, Private).SetValue(Rules, value);
        SimulationRules.Bind(Rules);
    }

    protected static GeneticParameters WalledGenes(float roofShare = 0.5f, float radius = 2f)
    {
        var genes = GeneticParameters.Default;
        genes.BuildRadius = radius;
        genes.BuildElongation = 0f;
        genes.BuildWallDensity = 1f;
        genes.BuildRoofShare = roofShare;
        genes.BuildHeight = 2f;
        genes.BuildOpenings = 1f;
        genes.BuildOpeningAngle = 0.25f;
        genes.BuildStorageShare = 0f;
        genes.BuildSymmetry = 1f;
        genes.BuildMaterial = 0f;
        return genes;
    }

    // A site over the nest developed on flat ground, as a body starts one but without reading the bare map for heights.
    protected BuildSite StartFlat(in GeneticParameters genes, uint seed = 7u)
    {
        Assert.IsTrue(Colony.Sites.TryAcquire(4, out var site));
        var limits = BuildingLimits.From(in SimulationRules.Frame);
        var rng = new XorShift32(seed);
        var materials = new[] { Material };
        Assert.IsTrue(BuildingDevelopment.Develop(in genes, new FlatProbe(), in limits, materials, ref rng, site.Plan));
        site.Begin(Anchor, 0d);
        return site;
    }

    protected bool Stands(BuildSite site, int index)
        => Map.TryGetObject(site.CellPos(index), site.Plan.CellAt(index).Level, out var inst) && inst.PrefabID == Material;

    protected StatsComponent Body(float energy)
    {
        var stats = new StatsComponent();
        stats.FillComponent(100f, 1000f);
        stats.En = energy;
        return stats;
    }

    protected readonly struct Stock : TheRavine.Generator.IBlueprintStock
    {
        private readonly int _count;
        public Stock(int count) => _count = count;
        public int StockOf(int objectId) => objectId == Material ? _count : 0;
    }
}
