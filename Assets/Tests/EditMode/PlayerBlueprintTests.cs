using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TheRavine.EntityControl;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using Unity.Mathematics;
using UnityEngine;

public class PlayerBlueprintTests
{
    private const int Wall = 1;
    private const int Roof = 2;
    private const float Rate = 1f;
    private const float Burst = 16f;

    private GameObject _go;
    private MapGenerator _map;
    private LongDictionary<ChunkData> _chunks;
    private ChunkData _chunk;
    private long _key;
    private ObjectInfoRegistry _registry;
    private BlueprintInfo _hut;
    private readonly List<ObjectInfo> _infos = new();
    private readonly long _anchor = Position2Int.Pack(20, 20);
    private readonly float2 _self = new(20, 20);

    [SetUp]
    public void SetUp()
    {
        _go = new GameObject("player blueprint");
        _map = _go.AddComponent<MapGenerator>();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(MapGenerator).GetField("chunkGenerationSettings", flags).SetValue(_map, new ChunkGenerationSettings());
        _chunks = (LongDictionary<ChunkData>)typeof(MapGenerator).GetField("mapData", flags).GetValue(_map);
        _key = Position2Int.Pack(0, 0);
        _chunk = new ChunkData();
        typeof(ChunkData).GetProperty("DetailLevel").SetValue(_chunk, (byte)0);
        _chunks[_key] = _chunk;
        _registry = ScriptableObject.CreateInstance<ObjectInfoRegistry>();
        foreach (var info in new[] { BlueprintFixtures.MakeObject(Wall), BlueprintFixtures.MakeObject(Roof) })
        {
            _infos.Add(info);
            _registry.objectInfos.Add(info);
        }
        _hut = BlueprintFixtures.MakeBlueprint(5, 16, 4,
            BlueprintFixtures.Cell(0, 0, 0, Wall),
            BlueprintFixtures.Cell(1, 0, 0, Wall),
            BlueprintFixtures.Cell(0, 1, 0, Wall),
            BlueprintFixtures.Cell(1, 1, 0, Wall),
            BlueprintFixtures.Cell(0, 0, 1, Roof),
            BlueprintFixtures.Cell(1, 0, 1, Roof),
            BlueprintFixtures.Cell(0, 1, 1, Roof),
            BlueprintFixtures.Cell(1, 1, 1, Roof));
        _registry.blueprints.Add(_hut);
        _registry.Rebuild();
    }

    [TearDown]
    public void TearDown()
    {
        _chunks.TryRemove(_key, out _);
        _chunk.Dispose();
        Object.DestroyImmediate(_go);
        Object.DestroyImmediate(_hut);
        foreach (var info in _infos) BlueprintFixtures.Destroy(info);
        Object.DestroyImmediate(_registry);
    }

    private PlayerItemLedger Stock(int walls, int roofs)
    {
        var ledger = new PlayerItemLedger();
        if (walls > 0) ledger.Credit(_infos[0].InventoryItemInfo, walls);
        if (roofs > 0) ledger.Credit(_infos[1].InventoryItemInfo, roofs);
        return ledger;
    }

    private int Walls(PlayerItemLedger ledger) => ledger.Count(_infos[0].InventoryItemInfo);
    private int Roofs(PlayerItemLedger ledger) => ledger.Count(_infos[1].InventoryItemInfo);

    private BlueprintOutcome Run(ref RateBudget budget, PlayerItemLedger ledger, bool active = true, float reach = 10f, long anchor = 0, int id = 5, float burst = Burst)
    {
        if (anchor == 0) anchor = _anchor;
        return PlayerBlueprint.Try(ref budget, 0.0, Rate, burst, active, _map, _registry, ledger, _self, reach, anchor, id);
    }

    private static int Extra(RateBudget budget)
    {
        int n = 0;
        while (budget.TryConsume(0.0, Rate, Burst)) n++;
        return n;
    }

    [Test]
    public void ARequestChargesOneBudgetUnitPerCell()
    {
        var budget = new RateBudget();
        var outcome = Run(ref budget, Stock(8, 8));
        Assert.IsTrue(outcome.Ok);
        Assert.AreEqual(8, outcome.Cells);
        Assert.AreEqual(8, outcome.Report.Placed);

        var reference = new RateBudget();
        for (int i = 0; i < 8; i++) Assert.IsTrue(reference.TryConsume(0.0, Rate, Burst));
        Assert.AreEqual(Extra(reference), Extra(budget));
    }

    [Test]
    public void TheLedgerIsDebitedByExactlyThePlacedObjects()
    {
        var ledger = Stock(6, 5);
        var budget = new RateBudget();
        var outcome = Run(ref budget, ledger);
        Assert.IsTrue(outcome.Ok);
        Assert.AreEqual(2, Walls(ledger));
        Assert.AreEqual(1, Roofs(ledger));
    }

    [Test]
    public void FlawedUnitsAreBuiltInFirstAndTheBrokenOnesAreGone()
    {
        var flawed = new ItemQuality(40, 3);
        var ledger = Stock(4, 4);
        ledger.Credit(_infos[0].InventoryItemInfo, 2, flawed);
        var budget = new RateBudget();
        var rolls = new Queue<float>(new[] { 0.9f, 0.1f });
        var outcome = PlayerBlueprint.Try(ref budget, 0.0, Rate, Burst, true, _map, _registry, ledger, _self, 10f, _anchor, 5, null, () => rolls.Dequeue());

        Assert.IsTrue(outcome.Ok);
        Assert.AreEqual(0, ledger.Count(_infos[0].InventoryItemInfo, flawed));
        Assert.AreEqual(1, Walls(ledger), "one flawed unit stayed whole and stands for a sound one");
        Assert.AreEqual(0, Roofs(ledger));
    }

    [Test]
    public void APlanThatLostTooMuchPlacesNothingAndCostsThePieces()
    {
        var flawed = new ItemQuality(40, 3);
        var ledger = Stock(3, 4);
        ledger.Credit(_infos[0].InventoryItemInfo, 1, flawed);
        var budget = new RateBudget();
        var outcome = PlayerBlueprint.Try(ref budget, 0.0, Rate, Burst, true, _map, _registry, ledger, _self, 10f, _anchor, 5, null, () => 0.9f);

        Assert.AreEqual(WorldEditResult.FellApart, outcome.Report.Result);
        Assert.AreEqual(0, outcome.Report.Placed);
        Assert.AreEqual(3, Walls(ledger));
        Assert.AreEqual(4, Roofs(ledger));
        Assert.AreEqual(0, _chunk.Objects.Length);
        CollectionAssert.AreEqual(new[] { Wall, flawed.Key, 1 }, outcome.Spent);
    }

    [Test]
    public void WithoutALedgerTheHostPlacesWithoutDebit()
    {
        var budget = new RateBudget();
        var outcome = Run(ref budget, null);
        Assert.IsTrue(outcome.Ok);
        Assert.AreEqual(8, outcome.Report.Placed);
    }

    private void AssertRefused(BlueprintRefusal expected, PlayerItemLedger ledger, int walls, int roofs, BlueprintOutcome outcome)
    {
        Assert.AreEqual(expected, outcome.Refusal);
        Assert.AreEqual(0, outcome.Report.Placed);
        Assert.AreEqual(walls, Walls(ledger));
        Assert.AreEqual(roofs, Roofs(ledger));
        Assert.AreEqual(0, _chunk.Objects.Length);
    }

    [Test]
    public void RefusedRequestsDebitNothingAndPlaceNothing()
    {
        var budget = new RateBudget();
        var ledger = Stock(8, 8);
        long distantAnchor = WorldEdits.BlueprintCellPos(_anchor, new Vector2Int(2, 0));

        AssertRefused(BlueprintRefusal.OutOfReach, ledger, 8, 8, Run(ref budget, ledger, reach: 1f, anchor: distantAnchor));
        AssertRefused(BlueprintRefusal.Unknown, ledger, 8, 8, Run(ref budget, ledger, id: 99));
        AssertRefused(BlueprintRefusal.Argument, ledger, 8, 8, Run(ref budget, ledger, id: -1));
        AssertRefused(BlueprintRefusal.Argument, ledger, 8, 8, Run(ref budget, ledger, id: 70000));
        AssertRefused(BlueprintRefusal.Inactive, ledger, 8, 8, Run(ref budget, ledger, active: false));
        AssertRefused(BlueprintRefusal.NotReady, ledger, 8, 8, PlayerBlueprint.Try(ref budget, 0.0, Rate, Burst, true, null, _registry, ledger, _self, 10f, _anchor, 5));

        var poor = Stock(3, 8);
        var outcome = Run(ref budget, poor);
        AssertRefused(BlueprintRefusal.World, poor, 3, 8, outcome);
        Assert.AreEqual(WorldEditResult.NotOwned, outcome.Report.Result);
        Assert.AreEqual(3, outcome.Report.Failed);
    }

    [Test]
    public void ACellOutOfReachRefusesTheWholeRequestEvenWhenTheAnchorIsInReach()
    {
        var ledger = Stock(8, 8);
        var budget = new RateBudget();
        var outcome = Run(ref budget, ledger, reach: MapGenerator.BuildScale * 0.75f);
        AssertRefused(BlueprintRefusal.World, ledger, 8, 8, outcome);
        Assert.AreEqual(WorldEditResult.Refused, outcome.Report.Result);
        Assert.IsTrue(WorldEdits.InReach(_self, _anchor, MapGenerator.BuildScale * 0.75f));
    }

    [Test]
    public void AnOccupiedCellRefusesTheWholeRequest()
    {
        var ledger = Stock(8, 8);
        var blocked = WorldEdits.BlueprintCellPos(_anchor, _hut.CellAt(1).Offset);
        Assert.IsTrue(_chunk.TryAddObject(MapGenerator.WorldToLocalIdxBuild(blocked), new ObjectInstInfo(Vector3.zero, Wall, 1)));
        var budget = new RateBudget();
        var outcome = Run(ref budget, ledger);
        Assert.AreEqual(BlueprintRefusal.World, outcome.Refusal);
        Assert.AreEqual(0, outcome.Report.Placed);
        Assert.AreEqual(8, Walls(ledger));
        Assert.AreEqual(8, Roofs(ledger));
        Assert.AreEqual(1, _chunk.Objects.Length);
    }

    [Test]
    public void ABlueprintLargerThanTheBurstIsRateRefused()
    {
        var budget = new RateBudget();
        var ledger = Stock(8, 8);
        var outcome = Run(ref budget, ledger, burst: 4f);
        AssertRefused(BlueprintRefusal.Rate, ledger, 8, 8, outcome);
    }

    [Test]
    public void SpammingRequestsIsCappedByTheBudget()
    {
        var budget = new RateBudget();
        int placed = 0;
        for (int i = 0; i < 100; i++)
        {
            var outcome = Run(ref budget, null);
            if (outcome.Ok)
            {
                placed += outcome.Report.Placed;
                for (int c = _hut.CellCount - 1; c >= 0; c--)
                    _map.RemoveObject(WorldEdits.BlueprintCellPos(_anchor, _hut.CellAt(c).Offset), _hut.CellAt(c).Level);
            }
        }
        Assert.LessOrEqual(placed, (int)(Burst + 1) + 8);
    }
}
