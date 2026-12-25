using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using Unity.Mathematics;
using UnityEngine;

public class ShelterTests
{
    private const int Wall = 1;
    private const int Roof = 2;
    private const int WideRoof = 3;
    private const int Tower = 4;

    private GameObject _go;
    private MapGenerator _map;
    private LongDictionary<ChunkData> _chunks;
    private ChunkData _chunk;
    private long _key;
    private ObjectInfoRegistry _registry;
    private SimulationRules _rules;
    private readonly List<ObjectInfo> _infos = new();
    private readonly long _cell = Position2Int.Pack(20, 20);
    private readonly long _next = Position2Int.Pack(21, 20);

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _go = new GameObject("shelter");
        _map = _go.AddComponent<MapGenerator>();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(MapGenerator).GetField("chunkGenerationSettings", flags).SetValue(_map, new ChunkGenerationSettings());
        _chunks = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", flags).GetValue(_map);
        _key = Position2Int.Pack(0, 0);
        _chunk = new ChunkData();
        typeof(ChunkData).GetProperty("DetailLevel").SetValue(_chunk, (byte)0);
        _chunks[_key] = _chunk;
        _registry = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        foreach (var info in new[]
                 {
                     BlueprintFixtures.MakeObject(Wall),
                     BlueprintFixtures.MakeObject(Roof),
                     BlueprintFixtures.MakeObject(WideRoof, 1, true, new[] { new Vector2Int(1, 0) }),
                     BlueprintFixtures.MakeObject(Tower, 2),
                 })
        {
            _infos.Add(info);
            _registry.objectInfos.Add(info);
        }
        _registry.Rebuild();
    }

    [TearDown]
    public void TearDown()
    {
        _chunks.TryRemove(_key, out _);
        _chunk.Dispose();
        Object.DestroyImmediate(_go);
        foreach (var info in _infos) BlueprintFixtures.Destroy(info);
        Object.DestroyImmediate(_registry);
        TestRules.Release(_rules);
    }

    private void Enable(bool value)
    {
        typeof(SimulationRules).GetField("sheltersEnabled", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_rules, value);
        SimulationRules.Bind(_rules);
    }

    private void Place(long pos, int id, int level) =>
        Assert.AreEqual(WorldEditResult.Ok, WorldEdits.TryPlace(_map, _registry, new float2(20, 20), 100f, pos, level, id, 1, 1, true, out _));

    [Test]
    public void ARoofMarksItsCellAndNoOther()
    {
        Place(_cell, Roof, 1);
        Assert.IsTrue(_map.HasRoofAt(_cell));
        Assert.IsFalse(_map.HasRoofAt(_next));
        Assert.IsFalse(_map.HasRoofAt(Position2Int.Pack(60, 60)));
        Assert.IsFalse(_map.HasRoofAt(Position2Int.Pack(-400, -400)));
    }

    [Test]
    public void AGroundObjectAloneIsNoRoof()
    {
        Place(_cell, Wall, 0);
        Assert.IsFalse(_map.HasRoofAt(_cell));
    }

    [Test]
    public void UpperCountMarksTheFootprintCellsOfAnUpperObject()
    {
        Place(_cell, WideRoof, 1);
        Assert.IsTrue(_map.HasRoofAt(_cell));
        Assert.IsTrue(_map.HasRoofAt(_next));
    }

    [Test]
    public void AMultiLevelObjectMarksItsCell()
    {
        Place(_cell, Tower, 0);
        Assert.IsTrue(_map.HasRoofAt(_cell));
    }

    [Test]
    public void RemovingTheRoofClearsTheMark()
    {
        Place(_cell, Roof, 1);
        Assert.IsTrue(_map.RemoveObject(_cell, 1));
        Assert.IsFalse(_map.HasRoofAt(_cell));
    }

    [Test]
    public void ShelteredReadsTheBuildCellUnderThePosition()
    {
        Enable(true);
        Place(_cell, Roof, 1);
        ref readonly var r = ref SimulationRules.Frame;
        Assert.IsTrue(CreatureCore.Sheltered(_map, new float2(20.2f, 20.9f), in r));
        Assert.IsTrue(CreatureCore.Sheltered(_map, new float2(20.9f, 20.1f), in r));
        Assert.IsFalse(CreatureCore.Sheltered(_map, new float2(21.1f, 20.5f), in r));
        Assert.IsFalse(CreatureCore.Sheltered(_map, new float2(20.5f, 21.1f), in r));
        Assert.IsFalse(CreatureCore.Sheltered(_map, new float2(19.9f, 20.5f), in r));
    }

    [Test]
    public void DisabledRuleOrNoMapShelterNothing()
    {
        Place(_cell, Roof, 1);
        Enable(false);
        Assert.IsFalse(CreatureCore.Sheltered(_map, new float2(20.5f, 20.5f), in SimulationRules.Frame));
        Enable(true);
        Assert.IsFalse(CreatureCore.Sheltered(null, new float2(20.5f, 20.5f), in SimulationRules.Frame));
    }

    [Test]
    public void ShelteredDoesNotAllocate()
    {
        Enable(true);
        Place(_cell, Roof, 1);
        bool result = false;
        AllocationAssert.Zero(() =>
        {
            result = CreatureCore.Sheltered(_map, new float2(20.5f, 20.5f), in SimulationRules.Frame);
        }, 500, "sheltered");
        Assert.IsTrue(result);
    }

    [Test]
    public void ARoofRelievesTheNightDrainTheWayANestDoes()
    {
        ref readonly var r = ref SimulationRules.Frame;
        float day = CreatureCore.EnvironmentDrainMul(0f, false, 0f, false, in r);
        float open = CreatureCore.EnvironmentDrainMul(0f, CreatureCore.ExposedAtNight(true, false, false), 0f, false, in r);
        float roofed = CreatureCore.EnvironmentDrainMul(0f, CreatureCore.ExposedAtNight(true, false, true), 0f, false, in r);
        float nested = CreatureCore.EnvironmentDrainMul(0f, CreatureCore.ExposedAtNight(true, true, false), 0f, false, in r);
        Assert.Greater(open, day);
        Assert.AreEqual(day, roofed);
        Assert.AreEqual(nested, roofed);
    }

    [Test]
    public void ARoofDoesNotRelieveWinterDrain()
    {
        ref readonly var r = ref SimulationRules.Frame;
        float open = CreatureCore.EnvironmentDrainMul(0f, CreatureCore.ExposedAtNight(false, false, false), 0f, true, in r);
        float roofed = CreatureCore.EnvironmentDrainMul(0f, CreatureCore.ExposedAtNight(false, false, true), 0f, true, in r);
        Assert.AreEqual(open, roofed);
    }

    [TestCase(false, false, false)]
    [TestCase(false, true, false)]
    [TestCase(true, false, false)]
    [TestCase(true, true, false)]
    [TestCase(true, false, true)]
    [TestCase(true, true, true)]
    [TestCase(false, false, true)]
    public void AgentAndPlayerInputsGiveTheSameDrainForTheSameShelteredState(bool night, bool atNest, bool sheltered)
    {
        ref readonly var r = ref SimulationRules.Frame;
        float agent = CreatureCore.EnvironmentDrainMul(0f, CreatureCore.ExposedAtNight(night, atNest, sheltered), 0f, false, in r, false);
        float player = CreatureCore.EnvironmentDrainMul(0f, CreatureCore.ExposedAtNight(night, atNest, sheltered), 0f, false, in r);
        Assert.AreEqual(agent, player);
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void WithSheltersDisabledTheExposureIsTheOldRule(bool night, bool atNest)
    {
        Enable(false);
        Place(_cell, Roof, 1);
        bool sheltered = CreatureCore.Sheltered(_map, new float2(20.5f, 20.5f), in SimulationRules.Frame);
        Assert.AreEqual(night && !atNest, CreatureCore.ExposedAtNight(night, atNest, sheltered));
    }
}
