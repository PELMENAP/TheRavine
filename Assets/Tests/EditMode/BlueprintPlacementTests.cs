using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using Unity.Mathematics;
using UnityEngine;

public class BlueprintPlacementTests
{
    private const int Wall = 1;
    private const int Roof = 2;
    private const int Tall = 3;

    private GameObject _go;
    private MapGenerator _map;
    private LongDictionary<ChunkData> _chunks;
    private ChunkData _chunk;
    private long _key;
    private ObjectInfoRegistry _registry;
    private readonly List<ObjectInfo> _infos = new();
    private readonly List<BlueprintInfo> _blueprints = new();
    private readonly long _anchor = Position2Int.Pack(20, 20);
    private readonly float2 _self = new(20, 20);

    [SetUp]
    public void SetUp()
    {
        _go = new GameObject("blueprint placement");
        _map = _go.AddComponent<MapGenerator>();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(MapGenerator).GetField("chunkGenerationSettings", flags).SetValue(_map, new ChunkGenerationSettings());
        _chunks = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", flags).GetValue(_map);
        _key = Position2Int.Pack(0, 0);
        _chunk = new ChunkData();
        typeof(ChunkData).GetProperty("DetailLevel").SetValue(_chunk, (byte)0);
        _chunks[_key] = _chunk;
        _registry = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        foreach (var info in new[] { BlueprintFixtures.MakeObject(Wall), BlueprintFixtures.MakeObject(Roof), BlueprintFixtures.MakeObject(Tall, 2) })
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
        foreach (var blueprint in _blueprints) Object.DestroyImmediate(blueprint);
        foreach (var info in _infos) BlueprintFixtures.Destroy(info);
        Object.DestroyImmediate(_registry);
    }

    private static BlueprintCell C(int x, int y, int level, int id) => BlueprintFixtures.Cell(x, y, level, id);

    private BlueprintInfo Make(params BlueprintCell[] cells)
    {
        var blueprint = BlueprintFixtures.MakeBlueprint(5, 16, 4, cells);
        _blueprints.Add(blueprint);
        return blueprint;
    }

    private BlueprintInfo Hut() => Make(
        C(0, 0, 0, Wall), C(1, 0, 0, Wall), C(0, 1, 0, Wall), C(1, 1, 0, Wall),
        C(0, 0, 1, Roof), C(1, 0, 1, Roof), C(0, 1, 1, Roof), C(1, 1, 1, Roof));

    private long PosOf(BlueprintInfo blueprint, int index) => WorldEdits.BlueprintCellPos(_anchor, blueprint.CellAt(index).Offset);

    private bool Has(BlueprintInfo blueprint, int index)
    {
        ref readonly BlueprintCell cell = ref blueprint.CellAt(index);
        return _map.TryGetObject(PosOf(blueprint, index), cell.Level, out ObjectInstInfo inst) && inst.PrefabID == cell.ObjectId;
    }

    private void Clear(BlueprintInfo blueprint)
    {
        for (int i = blueprint.CellCount - 1; i >= 0; i--)
            _map.RemoveObject(PosOf(blueprint, i), blueprint.CellAt(i).Level);
    }

    private int Placed(BlueprintInfo blueprint)
    {
        int n = 0;
        for (int i = 0; i < blueprint.CellCount; i++) if (Has(blueprint, i)) n++;
        return n;
    }

    private void Block(long pos) =>
        Assert.IsTrue(_chunk.TryAddObject(MapGenerator.WorldToLocalIdxBuild(pos), new ObjectInstInfo(Vector3.zero, Wall, 1)));

    [Test]
    public void BlueprintMatchesSingleCallsCellByCell()
    {
        var hut = Hut();
        var report = WorldEdits.TryPlaceBlueprint(_map, _registry, hut, _self, 10f, _anchor, id => 8);
        Assert.AreEqual(WorldEditResult.Ok, report.Result);
        Assert.AreEqual(hut.CellCount, report.Placed);
        Assert.AreEqual(-1, report.Failed);
        for (int i = 0; i < hut.CellCount; i++) Assert.IsTrue(Has(hut, i), $"cell {i}");

        Clear(hut);
        Assert.AreEqual(0, Placed(hut));

        for (int i = 0; i < hut.CellCount; i++)
        {
            ref readonly BlueprintCell cell = ref hut.CellAt(i);
            var single = WorldEdits.TryPlace(_map, _registry, _self, 10f, PosOf(hut, i), cell.Level, cell.ObjectId, 1, 8, true, out PlacementResult placement);
            Assert.AreEqual(WorldEditResult.Ok, single, $"cell {i}");
            Assert.AreEqual(PlacementResult.Ok, placement);
            Assert.IsTrue(Has(hut, i), $"single cell {i}");
        }
    }

    [Test]
    public void DryRunAgreesWithTheRealAttemptOnEveryCell()
    {
        var hut = Hut();
        Block(PosOf(hut, 3));
        for (int i = 0; i < hut.CellCount; i++)
        {
            ref readonly BlueprintCell cell = ref hut.CellAt(i);
            long pos = PosOf(hut, i);
            var dry = WorldEdits.CanPlace(_map, _registry, _self, 10f, pos, cell.Level, cell.ObjectId, 1, 1, out PlacementResult dryPlacement);
            int before = _chunk.Objects.Length;
            var real = WorldEdits.TryPlace(_map, _registry, _self, 10f, pos, cell.Level, cell.ObjectId, 1, 1, true, out PlacementResult realPlacement);
            Assert.AreEqual(real, dry, $"cell {i}");
            Assert.AreEqual(realPlacement, dryPlacement, $"cell {i}");
            Assert.AreEqual(real == WorldEditResult.Ok ? before + 1 : before, _chunk.Objects.Length, $"cell {i}");
        }
    }

    [Test]
    public void CanPlaceChangesNothing()
    {
        var hut = Hut();
        int version = _chunk.Version;
        int objects = _chunk.Objects.Length;
        for (int i = 0; i < hut.CellCount; i++)
        {
            ref readonly BlueprintCell cell = ref hut.CellAt(i);
            Assert.AreEqual(WorldEditResult.Ok, WorldEdits.CanPlace(_map, _registry, _self, 10f, PosOf(hut, i), cell.Level, cell.ObjectId, 1, 1, out _));
        }
        Assert.AreEqual(version, _chunk.Version);
        Assert.AreEqual(objects, _chunk.Objects.Length);
    }

    private void AssertUntouched(BlueprintInfo blueprint, int version, int objects, BlueprintResult report, int failed, WorldEditResult result)
    {
        Assert.AreEqual(failed, report.Failed);
        Assert.AreEqual(result, report.Result);
        Assert.AreEqual(0, report.Placed);
        Assert.AreEqual(version, _chunk.Version);
        Assert.AreEqual(objects, _chunk.Objects.Length);
        Assert.AreEqual(0, Placed(blueprint));
    }

    [Test]
    public void OutOfReachLeavesTheWorldUnchanged()
    {
        var hut = Hut();
        int version = _chunk.Version, objects = _chunk.Objects.Length;
        var report = WorldEdits.TryPlaceBlueprint(_map, _registry, hut, _self, 1.25f, _anchor, id => 8);
        AssertUntouched(hut, version, objects, report, 3, WorldEditResult.Refused);
    }

    [Test]
    public void OccupiedCellLeavesTheWorldUnchanged()
    {
        var hut = Hut();
        Block(PosOf(hut, 2));
        int version = _chunk.Version, objects = _chunk.Objects.Length;
        var report = WorldEdits.TryPlaceBlueprint(_map, _registry, hut, _self, 10f, _anchor, id => 8);
        Assert.AreEqual(PlacementResult.Occupied, report.Placement);
        Assert.AreEqual(0, report.Placed);
        Assert.AreEqual(2, report.Failed);
        Assert.AreEqual(WorldEditResult.Rejected, report.Result);
        Assert.AreEqual(version, _chunk.Version);
        Assert.AreEqual(objects, _chunk.Objects.Length);
        Assert.IsFalse(Has(hut, 0));
    }

    [Test]
    public void StockIsCountedAcrossCells()
    {
        var hut = Hut();
        int version = _chunk.Version, objects = _chunk.Objects.Length;
        var report = WorldEdits.TryPlaceBlueprint(_map, _registry, hut, _self, 10f, _anchor, id => id == Wall ? 3 : 8);
        AssertUntouched(hut, version, objects, report, 3, WorldEditResult.NotOwned);

        report = WorldEdits.TryPlaceBlueprint(_map, _registry, hut, _self, 10f, _anchor, id => id == Roof ? 0 : 8);
        AssertUntouched(hut, version, objects, report, 4, WorldEditResult.NotOwned);

        report = WorldEdits.TryPlaceBlueprint(_map, _registry, hut, _self, 10f, _anchor, id => 4);
        Assert.AreEqual(WorldEditResult.Ok, report.Result);
        Assert.AreEqual(8, report.Placed);
    }

    [Test]
    public void InvalidLevelLeavesTheWorldUnchanged()
    {
        var tooHigh = Make(C(0, 0, ObjectInfo.MaxLevels - 1, Tall));
        int version = _chunk.Version, objects = _chunk.Objects.Length;
        var report = WorldEdits.TryPlaceBlueprint(_map, _registry, tooHigh, _self, 10f, _anchor, id => 8);
        AssertUntouched(tooHigh, version, objects, report, -1, WorldEditResult.Refused);

        var single = WorldEdits.CanPlace(_map, _registry, _self, 10f, _anchor, ObjectInfo.MaxLevels, Wall, 1, 1, out PlacementResult placement);
        Assert.AreEqual(WorldEditResult.Refused, single);
        Assert.AreEqual(PlacementResult.InvalidLevels, placement);
    }

    [Test]
    public void ACellRejectedDuringApplyKeepsTheEarlierCellsAndIsReported()
    {
        var hut = Hut();
        int calls = 0;
        var report = WorldEdits.TryPlaceBlueprint(_map, _registry, hut, _self, 10f, _anchor, id =>
        {
            if (++calls == 4) Block(PosOf(hut, 2));
            return 8;
        });
        Assert.AreEqual(2, report.Placed);
        Assert.AreEqual(2, report.Failed);
        Assert.AreEqual(WorldEditResult.Rejected, report.Result);
        Assert.AreEqual(PlacementResult.Occupied, report.Placement);
        Assert.IsTrue(Has(hut, 0));
        Assert.IsTrue(Has(hut, 1));
        Assert.IsFalse(Has(hut, 3));
    }

    [Test]
    public void MissingBlueprintPlacesNothing()
    {
        var report = WorldEdits.TryPlaceBlueprint(_map, _registry, null, _self, 10f, _anchor, id => 8);
        Assert.AreEqual(WorldEditResult.Refused, report.Result);
        Assert.AreEqual(0, report.Placed);
    }
}
