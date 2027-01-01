using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// Loose rocks a body can lift and the nest's dressing of them into blocks.
[Category("Core")]
public class StoneTests : BuildingWorldFixture
{
    private readonly List<ObjectInfo> _rocks = new();

    [SetUp]
    public void SetUp() => Build();

    [TearDown]
    public void TearDown()
    {
        foreach (ObjectInfo rock in _rocks) BlueprintFixtures.Destroy(rock);
        _rocks.Clear();
        Release();
    }

    private ObjectInfo Rock(ushort id, float size)
    {
        ObjectInfo info = BlueprintFixtures.MakeObject(id, buildGrid: false);
        typeof(ObjectInfo).GetField("stoneSize", Private).SetValue(info, size);
        _rocks.Add(info);
        return info;
    }

    [Test]
    public void ARockYieldsBlocksByItsVolume()
    {
        Assert.AreEqual(0.5f, Rules.StoneBlocks(1f), 1e-5f);
        Assert.AreEqual(4f, Rules.StoneBlocks(2f), 1e-5f);
        Assert.AreEqual(Rules.StoneBlocks(2f) * 8f, Rules.StoneBlocks(4f), 1e-4f);
    }

    [Test]
    public void OnlyRocksWithinTheGatherLimitAreLifted()
    {
        ObjectInfo small = Rock(50, 2f), big = Rock(51, 4f), plain = Rock(52, 0f);
        var item = new ObjectInstInfo(Vector3.zero, 50, 1);

        Assert.IsTrue(ObjectSensor.IsStone(small, in item));
        Assert.IsTrue(ObjectSensor.IsPortable(small, in item));
        Assert.IsFalse(ObjectSensor.IsStone(big, in item), "wider than the limit");
        Assert.IsFalse(ObjectSensor.IsStone(plain, in item), "not stone");

        SetRule("stoneGatherMaxSize", 4f);
        Assert.IsTrue(ObjectSensor.IsStone(big, in item), "the limit is a rule");

        SetRule("buildingsEnabled", false);
        Assert.IsFalse(ObjectSensor.IsStone(small, in item), "no stone work without buildings");
    }

    [Test]
    public void AChunkOfTheBuildGridIsLiftedLikeAnyOtherStone()
    {
        ObjectInfo chunk = BlueprintFixtures.MakeObject(53, buildGrid: true);
        typeof(ObjectInfo).GetField("stoneSize", Private).SetValue(chunk, 1f);
        _rocks.Add(chunk);
        var item = new ObjectInstInfo(Vector3.zero, 53, 1);

        Assert.IsTrue(ObjectSensor.IsStone(chunk, in item));
        Assert.IsTrue(ObjectSensor.IsPortable(chunk, in item));
    }

    [Test]
    public void TheNestTurnsItsStoneIntoBlocksAtTheCostOfStorage()
    {
        NestState nest = Colony.Nest;
        nest.Stone = 3.5f;
        nest.Storage = 10f;

        int made = StoneWorks.Sweep(Colonies, Map, Registry, in SimulationRules.Frame);

        Assert.AreEqual(3, made);
        Assert.AreEqual(0.5f, nest.Stone, 1e-4f);
        Assert.AreEqual(10f - 3f * Rules.StoneBlockEnergy, nest.Storage, 1e-4f);
    }

    [Test]
    public void ASweepMakesNoMoreThanItsBudgetAndLeavesTheRestInStock()
    {
        SetRule("stoneSweepBudget", 2);
        NestState nest = Colony.Nest;
        nest.Stone = 5f;
        nest.Storage = 100f;

        Assert.AreEqual(2, StoneWorks.Sweep(Colonies, Map, Registry, in SimulationRules.Frame));
        Assert.AreEqual(3f, nest.Stone, 1e-4f);
    }

    [Test]
    public void ANestThatCannotPayKeepsItsStone()
    {
        NestState nest = Colony.Nest;
        nest.Stone = 3f;
        nest.Storage = 0.5f * Rules.StoneBlockEnergy;

        Assert.AreEqual(0, StoneWorks.Sweep(Colonies, Map, Registry, in SimulationRules.Frame));
        Assert.AreEqual(3f, nest.Stone, 1e-4f);
    }

    [Test]
    public void LessThanABlockOfStoneMakesNothing()
    {
        Colony.Nest.Stone = 0.9f;
        Colony.Nest.Storage = 10f;
        Assert.AreEqual(0, StoneWorks.Sweep(Colonies, Map, Registry, in SimulationRules.Frame));
    }

    [Test]
    public void NothingIsDressedWhileBuildingsAreOff()
    {
        SetRule("buildingsEnabled", false);
        Colony.Nest.Stone = 3f;
        Colony.Nest.Storage = 10f;
        Assert.AreEqual(0, StoneWorks.Sweep(Colonies, Map, Registry, in SimulationRules.Frame));
    }
}
