using System;
using NUnit.Framework;
using Random = Unity.Mathematics.Random;

[Category("Core")]
public class SlotMachineTests
{
    private const int Player = -1;
    private const int House = 900;

    private SimulationRules _rules;
    private readonly byte[] _grids = new byte[SlotLaw.MaxGrids * SlotLaw.Cells];

    [SetUp]
    public void SetUp() => _rules = TestRules.Bind();

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    [TestCase(1)]
    [TestCase(3)]
    [TestCase(5)]
    [TestCase(9)]
    public void EveryNumberOfLinesReturnsNinetyFourHundredths(int lines)
    {
        const int Coins = 2, Spins = 600_000;
        SlotSet set = _rules.Slot;
        var rng = new Random(1000u + (uint)lines);
        long won = 0;
        for (int i = 0; i < Spins; i++) won += SlotLaw.Play(lines, Coins, in set, ref rng, _grids, out _);

        Assert.AreEqual(0.94, won / (double)(Spins * SlotLaw.Cost(lines, Coins)), 0.03);
    }

    [Test]
    public void ASpinKeepsEveryGridItRolled()
    {
        SlotSet set = _rules.Slot;
        var rng = new Random(7u);
        int free = 0;
        for (int i = 0; i < 2000; i++)
        {
            long win = SlotLaw.Play(3, 10, in set, ref rng, _grids, out int played);
            Assert.That(played, Is.InRange(1, 1 + set.FreeGames));
            if (played > 1) free++;
            for (int cell = 0; cell < played * SlotLaw.Cells; cell++) Assert.Less(_grids[cell], SlotLaw.Symbols);
            Assert.AreEqual(win, SlotLaw.Settle(_grids.AsSpan(0, played * SlotLaw.Cells), 3, 10, in set, out int settled));
            Assert.AreEqual(played, settled);
        }
        Assert.Greater(free, 0);
    }

    [Test]
    public void TheHouseNeverPaysMoreThanItsShareAndNoMoneyIsMade()
    {
        var accounts = new MoneyAccounts();
        accounts.Mint(Player, 100_000);
        accounts.Mint(House, 1000);
        var rng = new Random(11u);
        int[] lines = { 1, 3, 5, 9 };
        int spun = 0, paid = 0, refused = 0;

        for (int i = 0; i < 4000; i++)
        {
            long house = accounts.BalanceOf(House), player = accounts.BalanceOf(Player);
            int played = lines[i % lines.Length];
            var result = SlotMachine.TrySpin(accounts, Player, House, played, 1, _rules, ref rng, _grids, out long win, out _);
            if (result != CasinoResult.Ok)
            {
                Assert.AreEqual(CasinoResult.HouseShort, result);
                Assert.AreEqual(player, accounts.BalanceOf(Player));
                Assert.AreEqual(house, accounts.BalanceOf(House));
                refused++;
                continue;
            }
            spun++;
            if (win > 0) paid++;
            Assert.LessOrEqual(win, MoneyAccounts.Share(house, _rules.SlotMaxWinShare));
            Assert.AreEqual(player - played + win, accounts.BalanceOf(Player));
            Assert.AreEqual(101_000, accounts.Stock, $"spin {i}");
            Assert.GreaterOrEqual(accounts.BalanceOf(House), 0);
        }

        Assert.Greater(spun, 1000);
        Assert.Greater(paid, 100);
        Assert.Greater(refused, 0);
        Assert.AreEqual(0, accounts.Ledger.Residual(accounts.Stock));
    }

    [Test]
    public void AHouseOneCoinShortRefusesAndMovesNothing()
    {
        var accounts = new MoneyAccounts();
        accounts.Mint(Player, 100);
        accounts.Mint(House, 999);
        var rng = new Random(3u);

        Assert.AreEqual(4, SlotMachine.MaxCost(999, _rules));
        Assert.AreEqual(CasinoResult.HouseShort,
            SlotMachine.TrySpin(accounts, Player, House, 1, 5, _rules, ref rng, _grids, out long win, out int played));
        Assert.AreEqual(0, win);
        Assert.AreEqual(0, played);
        Assert.AreEqual(100, accounts.BalanceOf(Player));
        Assert.AreEqual(999, accounts.BalanceOf(House));

        accounts.Mint(House, 1);
        Assert.AreEqual(CasinoResult.Ok, SlotMachine.TrySpin(accounts, Player, House, 1, 5, _rules, ref rng, _grids, out _, out _));
    }

    [TestCase(0, 0)]
    [TestCase(200, 1)]
    [TestCase(1000, 5)]
    [TestCase(100_000, 500)]
    public void TheHouseCoversACostByItsShare(long balance, long cost) => Assert.AreEqual(cost, SlotMachine.MaxCost(balance, _rules));

    [Test]
    public void ABadRequestTakesNothing()
    {
        var accounts = new MoneyAccounts();
        accounts.Mint(Player, 100);
        accounts.Mint(House, 1_000_000);
        var rng = new Random(3u);

        CasinoResult Spin(int lines, int coins, int house = House)
            => SlotMachine.TrySpin(accounts, Player, house, lines, coins, _rules, ref rng, _grids, out _, out _);

        Assert.AreEqual(CasinoResult.BadRequest, Spin(0, 1));
        Assert.AreEqual(CasinoResult.BadRequest, Spin(2, 1));
        Assert.AreEqual(CasinoResult.BadRequest, Spin(1, 0));
        Assert.AreEqual(CasinoResult.BadRequest, Spin(1, _rules.Slot.MaxCoins + 1));
        Assert.AreEqual(CasinoResult.BadRequest, Spin(1, 1, Player), "the player is the house");
        Assert.AreEqual(CasinoResult.HouseShort, Spin(1, 1, 901));
        Assert.AreEqual(CasinoResult.NoMoney, Spin(9, 12));

        Assert.AreEqual(100, accounts.BalanceOf(Player));
        Assert.AreEqual(1_000_000, accounts.BalanceOf(House));
    }
}
