using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;

[Category("Core")]
public class PeddlerTests
{
    private const int Toadstool = 12;

    private struct Thing
    {
        public float2 At;
        public int Good;
        public float Units;
    }

    private sealed class FakeField : IPeddlerWorld
    {
        public readonly List<Thing> Things = new();
        public float2 Centre = new(200f, 0f);
        public int Taken;

        public bool TryFindGoods(float away, out long place, out float2 centre, out int goods)
        {
            place = 1L;
            centre = Centre;
            goods = Things.Count;
            return goods > 0;
        }

        public bool TryNearestGood(long place, float2 at, int keep, out long cell, out float2 position)
        {
            cell = -1L;
            position = default;
            float best = float.MaxValue;
            for (int i = 0; i < Things.Count; i++)
            {
                float d = math.distance(Things[i].At, at);
                if (d >= best) continue;
                best = d;
                cell = i;
                position = Things[i].At;
            }
            return Things.Count > keep;
        }

        public float Take(float2 at, long cell, out int good)
        {
            Thing thing = Things[(int)cell];
            Things.RemoveAt((int)cell);
            Taken++;
            good = thing.Good;
            return thing.Units;
        }
    }

    private SimulationRules _rules;
    private ColonyRegistry _registry;
    private WorldEconomy _economy;
    private FakeField _field;

    private void Set(string name, object value)
    {
        typeof(SimulationRules).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(_rules, value);
        SimulationRules.Bind(_rules);
    }

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        Set("economyEnabled", true);
        _registry = new ColonyRegistry();
        _registry.Add(float2.zero, null, 8).AddMember(new EntityModel());
        _registry.Add(new float2(500f, 0f), null, 8).AddMember(new EntityModel());
        _economy = new WorldEconomy(_registry, _rules);
        Assert.IsTrue(_economy.Load(null));
        _economy.Bind(true);
        _field = new FakeField();
        _economy.Peddlers.World = _field;
        for (int i = 0; i < 8; i++) _field.Things.Add(new Thing { At = _field.Centre + new float2(i * 2f, 3f), Good = Toadstool, Units = 1f });
        _field.Things.Add(new Thing { At = _field.Centre + new float2(-3f, 0f), Good = _rules.StoneBlockId, Units = 0.6f });
        _field.Things.Add(new Thing { At = _field.Centre + new float2(-5f, 0f), Good = _rules.StoneBlockId, Units = 0.6f });
    }

    [TearDown]
    public void TearDown()
    {
        _registry.Dispose();
        TestRules.Release(_rules);
    }

    private void Run(int steps)
    {
        for (int i = 0; i < steps; i++) _economy.Peddlers.Step(1f, 0d, _registry);
    }

    [Test]
    public void APeddlerCarriesWhatItPickedUpAndNothingElse()
    {
        Set("peddlerLeaveShare", 0.5f);
        long treasury = _economy.Accounts.BalanceOf(WorldEconomy.AccountOf(_registry[0]));
        Run(1);
        Assert.AreEqual(1, _economy.Peddlers.Count);
        Run(400);

        Assert.AreEqual(0, _economy.Peddlers.Count);
        Assert.AreEqual(1L, _economy.Peddlers.Arrived);
        Assert.AreEqual(5, _field.Things.Count, "half of the goods stay to grow");
        int shelf = _economy.Maker.Stock.Of(Toadstool) + _economy.Maker.Stock.Of(_rules.StoneBlockId);
        Assert.AreEqual((double)shelf, _economy.Peddlers.Delivered);
        Assert.Greater(shelf, 0);
        Assert.LessOrEqual(shelf, _field.Taken);
        Assert.Greater(_economy.Accounts.BalanceOf(WorldEconomy.AccountOf(_registry[0])), treasury, "the nearest nest is paid");
        Assert.AreEqual(0, _economy.Accounts.Ledger.Residual(_economy.Accounts.Stock));
    }

    [Test]
    public void AFullShelfAndTheFlagSendNobodyOut()
    {
        _economy.Maker.Stock.Add(Toadstool, _rules.PeddlerShelf);
        Run(2);
        Assert.AreEqual(0, _economy.Peddlers.Count);

        Assert.IsTrue(_economy.Maker.Stock.TryRemove(Toadstool, _rules.PeddlerShelf));
        Set("peddlersEnabled", false);
        _economy.Peddlers.Step(1f, 1e6, _registry);
        Assert.AreEqual(0, _economy.Peddlers.Count);
    }

    [Test]
    public void ALoadOnTheWayIsSavedAsStockOfTheMaker()
    {
        Run(20);
        Assert.AreEqual(1, _economy.Peddlers.Count);
        var bag = new GoodsBag();
        _economy.Peddlers.CopyLoads(bag);
        Assert.Greater(bag.Count, 0);

        var save = _economy.Capture();
        Assert.Contains(bag.GoodAt(0), save.vaultGoods);
    }
}
