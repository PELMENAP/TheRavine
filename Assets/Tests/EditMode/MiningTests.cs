using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.Inventory;
using TheRavine.ObjectControl;
using Unity.Mathematics;
using UnityEngine;

// A rock that no hand lifts, the tool that breaks it off and the time it takes.
public class MiningTests
{
    private const int Rock = 1;
    private const int Maul = 2;
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

    private GameObject _go;
    private MapGenerator _map;
    private LongDictionary<ChunkData> _chunks;
    private ChunkData _chunk;
    private long _key;
    private ObjectInfoRegistry _registry;
    private ObjectInfo _rock, _maul;
    private readonly float2 _self = new(20, 20);
    private readonly long _cell = Position2Int.Pack(21, 20);

    [SetUp]
    public void SetUp()
    {
        _go = new GameObject("mining");
        _map = _go.AddComponent<MapGenerator>();
        typeof(MapGenerator).GetField("chunkGenerationSettings", Flags).SetValue(_map, new ChunkGenerationSettings());
        _chunks = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", Flags).GetValue(_map);
        _key = Position2Int.Pack(0, 0);
        _chunk = new ChunkData();
        typeof(ChunkData).GetProperty("DetailLevel").SetValue(_chunk, (byte)0);
        _chunks[_key] = _chunk;
        _registry = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        _rock = BlueprintFixtures.MakeObject(Rock);
        _maul = BlueprintFixtures.MakeObject(Maul);
        Set(_rock, "needsTool", true);
        Set(_maul, "mineSpeed", 2f);
        _registry.objectInfos.AddRange(new List<ObjectInfo> { _rock, _maul });
        _registry.Rebuild();
        Assert.AreEqual(WorldEditResult.Ok, WorldEdits.TryPlace(_map, _registry, _self, 100f, _cell, 0, Rock, 1, 1, true, out _));
    }

    [TearDown]
    public void TearDown()
    {
        _chunks.TryRemove(_key, out _);
        _chunk.Dispose();
        Object.DestroyImmediate(_go);
        BlueprintFixtures.Destroy(_rock);
        BlueprintFixtures.Destroy(_maul);
        Object.DestroyImmediate(_registry);
    }

    private static void Set(ObjectInfo info, string field, object value) => typeof(ObjectInfo).GetField(field, Flags).SetValue(info, value);

    [Test]
    public void NoHandLiftsWhatNeedsATool()
    {
        Assert.AreEqual(WorldEditResult.NeedsTool, WorldEdits.TryPickUp(_map, _registry, _self, 100f, _cell, 0, true, true, out _, out int amount));
        Assert.AreEqual(0, amount);
        Assert.AreEqual(1, _chunk.Objects.Length);
        Assert.IsFalse(ObjectTraits.CanLift(_rock), "the same for every creature");
        Assert.IsTrue(ObjectTraits.CanLift(_maul));
    }

    [Test]
    public void MiningTakesItAndKeepsReachAndRoom()
    {
        Assert.AreEqual(WorldEditResult.Refused, WorldEdits.TryMine(_map, _registry, _self, 0.5f, _cell, 0, true, true, out _, out _), "too far");
        Assert.AreEqual(WorldEditResult.Refused, WorldEdits.TryMine(_map, _registry, _self, 100f, _cell, 0, false, true, out _, out _), "no room");
        Assert.AreEqual(1, _chunk.Objects.Length);

        Assert.AreEqual(WorldEditResult.Ok, WorldEdits.TryMine(_map, _registry, _self, 100f, _cell, 0, true, true, out int prefab, out int amount));
        Assert.AreEqual(Rock, prefab);
        Assert.AreEqual(1, amount);
        Assert.AreEqual(0, _chunk.Objects.Length);
    }

    [Test]
    public void OnlyAToolMinesAndOnlyWhatNeedsOne()
    {
        Assert.IsTrue(MiningLaw.CanMine(_rock, _maul));
        Assert.IsFalse(MiningLaw.CanMine(_rock, _rock));
        Assert.IsFalse(MiningLaw.CanMine(_rock, null));
        Assert.IsFalse(MiningLaw.CanMine(_maul, _maul));
        Assert.IsFalse(MiningLaw.CanMine(null, _maul));
    }

    [Test]
    public void TheWorkLastsTheTimeOfTheRulesDividedByTheSpeedOfTheTool()
    {
        Assert.IsTrue(_map.TryGetObject(_cell, 0, out ObjectInstInfo target));
        MiningWork work = MiningWork.Begin(_cell, 0, in target, _maul, 10d, 5f);

        Assert.IsTrue(work.Active);
        Assert.IsFalse(work.Done(12.4d));
        Assert.IsTrue(work.Done(12.5d));
        Assert.IsTrue(work.IsOn(in target));

        var other = new ObjectInstInfo(target.Position + Vector3.right, target.PrefabID, 1);
        Assert.IsFalse(work.IsOn(in other), "another block of the same kind is new work");
        Assert.IsFalse(default(MiningWork).Active);
    }

    [Test]
    public void TheBarNeverRunsPastItsEnd()
    {
        Assert.AreEqual(0f, MineBar.Share(1f, 0f));
        Assert.AreEqual(0.5f, MineBar.Share(2.5f, 5f), 1e-5f);
        Assert.AreEqual(1f, MineBar.Share(9f, 5f));
    }
}
