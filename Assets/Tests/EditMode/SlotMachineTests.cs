using System.Collections.Generic;
using NUnit.Framework;
using Random = Unity.Mathematics.Random;

public class SlotMachineTests
{
    private const int Player = -1;
    private const int House = 900;

    private SimulationRules _rules;
    private CalculateWin _lines;
    private readonly int[,] _grid = new int[CasinoSlots.heightCasino, CasinoSlots.lengthCasino];
    private readonly List<byte> _grids = new();

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _lines = new CalculateWin(_rules.CasinoPays);
    }

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void EveryLevelReturnsNinetyFourHundredths(int level)
    {
        const int Bet = 10, Spins = 600_000;
        var rng = new Random(1000u + (uint)level);
        long won = 0;
        for (int i = 0; i < Spins; i++) won += SlotMachine.Play(level, Bet, _lines, _rules, ref rng, _grid, null);

        Assert.AreEqual(0.94, won / (double)(Spins * SlotMachine.Cost(level, Bet)), 0.03);
    }

    [Test]
    public void ASpinKeepsEveryGridItRolled()
    {
        var rng = new Random(7u);
        for (int i = 0; i < 2000; i++)
        {
            _grids.Clear();
            SlotMachine.Play(1, 10, _lines, _rules, ref rng, _grid, _grids);
            Assert.AreEqual(0, _grids.Count % SlotMachine.CellsPerGrid);
            Assert.GreaterOrEqual(_grids.Count, SlotMachine.CellsPerGrid);
            foreach (byte symbol in _grids) Assert.Less(symbol, SlotMachine.Symbols);
        }
    }

    [Test]
    public void TheHouseNeverPaysMoreThanItsShareAndNoMoneyIsMade()
    {
        var accounts = new MoneyAccounts();
        accounts.Mint(Player, 100_000);
        accounts.Mint(House, 400);
        var rng = new Random(11u);
        int paid = 0, gambled = 0, capped = 0;

        for (int i = 0; i < 4000; i++)
        {
            long house = accounts.BalanceOf(House), player = accounts.BalanceOf(Player);
            var result = SlotMachine.TrySpin(accounts, Player, House, 1 + i % 3, 10, _lines, _rules, ref rng, _grid, null,
                out long win, out long limit);
            Assert.AreEqual(SlotMachine.Limit(house, _rules), limit);
            if (result != CasinoResult.Ok)
            {
                Assert.AreEqual(player, accounts.BalanceOf(Player));
                Assert.AreEqual(house, accounts.BalanceOf(House));
                continue;
            }
            Assert.LessOrEqual(win, limit);
            if (win == limit) capped++;
            if (win > 0) paid++;

            long stake = win;
            while (SlotMachine.TryGamble(accounts, Player, House, ref stake, 1, _rules, ref rng, out int card) == CasinoResult.Ok)
            {
                gambled++;
                Assert.That(card, Is.InRange(1, 2));
                Assert.LessOrEqual(stake, limit);
            }
            Assert.AreEqual(100_400, accounts.Stock, $"spin {i}");
            Assert.GreaterOrEqual(accounts.BalanceOf(House), 0);
        }

        Assert.Greater(paid, 100);
        Assert.Greater(gambled, 100);
        Assert.Greater(capped, 0);
        Assert.AreEqual(0, accounts.Ledger.Residual(accounts.Stock));
    }

    [Test]
    public void ABadRequestTakesNothing()
    {
        var accounts = new MoneyAccounts();
        accounts.Mint(Player, 100);
        accounts.Mint(House, 10_000);
        var rng = new Random(3u);

        CasinoResult Spin(int level, int bet, int house = House)
            => SlotMachine.TrySpin(accounts, Player, house, level, bet, _lines, _rules, ref rng, _grid, null, out _, out _);

        Assert.AreEqual(CasinoResult.BadRequest, Spin(0, 10));
        Assert.AreEqual(CasinoResult.BadRequest, Spin(4, 10));
        Assert.AreEqual(CasinoResult.BadRequest, Spin(1, 15));
        Assert.AreEqual(CasinoResult.BadRequest, Spin(1, _rules.CasinoMaxBet + 10));
        Assert.AreEqual(CasinoResult.BadRequest, Spin(1, 10, Player));
        Assert.AreEqual(CasinoResult.HouseEmpty, Spin(1, 10, 901));
        Assert.AreEqual(CasinoResult.NoMoney, Spin(3, 20));
        long stake = 0;
        Assert.AreEqual(CasinoResult.NoGamble, SlotMachine.TryGamble(accounts, Player, House, ref stake, 1, _rules, ref rng, out _));
        stake = 10;
        Assert.AreEqual(CasinoResult.NoGamble, SlotMachine.TryGamble(accounts, Player, House, ref stake, 3, _rules, ref rng, out _));

        Assert.AreEqual(100, accounts.BalanceOf(Player));
        Assert.AreEqual(10_000, accounts.BalanceOf(House));
    }
}
