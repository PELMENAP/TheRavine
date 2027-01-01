using System;
using NUnit.Framework;
using Random = Unity.Mathematics.Random;

[Category("Core")]
public class SlotLawTests
{
    private const byte Branch = 0, Bark = 1, Resin = 2, Porcini = 3, Maul = 4, Radio = 5, Wild = 6, Torch = 7;
    private const int Middle = 0, Top = 1, Bottom = 2;

    private SimulationRules _rules;
    private SlotSet _set;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _set = _rules.Slot;
    }

    [TearDown]
    public void TearDown() => TestRules.Release(_rules);

    // No line of three in a row pays on it: the first three reels share no symbol.
    private static byte[] Blank() => new byte[]
    {
        Branch, Bark, Resin, Branch, Bark,
        Branch, Bark, Resin, Branch, Bark,
        Branch, Bark, Resin, Branch, Bark,
    };

    private static byte[] With(int line, params byte[] symbols)
    {
        byte[] grid = Blank();
        for (int reel = 0; reel < symbols.Length; reel++) grid[SlotLaw.CellOf(line, reel)] = symbols[reel];
        return grid;
    }

    private int Pay(byte[] grid, int line) => SlotLaw.LinePay(grid, line, _set.Symbols, out _);

    private long Win(byte[] grids, int lines, int coins, out int played) => SlotLaw.Settle(grids, lines, coins, in _set, out played);

    [Test]
    public void ABlankGridPaysNothing()
    {
        for (int line = 0; line < SlotLaw.MaxLines; line++) Assert.AreEqual(0, Pay(Blank(), line), $"line {line}");
        Assert.AreEqual(0, Win(Blank(), 9, 10, out int played));
        Assert.AreEqual(1, played);
    }

    [Test]
    public void AWildAtTheStartOfALineSubstitutes()
    {
        for (int line = 0; line < SlotLaw.MaxLines; line++)
        {
            Assert.AreEqual(_set.Symbols[Porcini].pay4, Pay(With(line, Wild, Porcini, Porcini, Wild, Bark), line), $"line {line}");
            Assert.AreEqual(_set.Symbols[Porcini].pay5, Pay(With(line, Wild, Wild, Porcini, Porcini, Wild), line), $"line {line}");
        }
    }

    [Test]
    public void ThreeWildsBeforeACheapSymbolPayTheBetterOfTheTwo()
    {
        Assert.AreEqual(_set.Symbols[Radio].pay3, Pay(With(Middle, Wild, Wild, Wild, Branch, Bark), Middle));
        Assert.AreEqual(3, Run(With(Middle, Wild, Wild, Wild, Branch, Bark)));
        Assert.AreEqual(_set.Symbols[Maul].pay5, Pay(With(Middle, Wild, Wild, Wild, Maul, Maul), Middle));
    }

    private int Run(byte[] grid)
    {
        SlotLaw.LinePay(grid, Middle, _set.Symbols, out int run);
        return run;
    }

    [Test]
    public void FiveWildsPayAsTheDearestSymbolAndKeepTheWinsOfOtherLines()
    {
        byte[] grid = With(Middle, Wild, Wild, Wild, Wild, Wild);
        for (int reel = 0; reel < 3; reel++) grid[SlotLaw.CellOf(Top, reel)] = Resin;

        Assert.AreEqual(_set.Symbols[Radio].pay5, Pay(grid, Middle));
        Assert.AreEqual(_set.Symbols[Resin].pay3, Pay(grid, Top));
        Assert.AreEqual(_set.Symbols[Radio].pay5 + _set.Symbols[Resin].pay3, Win(grid, 3, 1, out _) - Pay(grid, Bottom));
    }

    [Test]
    public void AGapEndsARunOnEveryLine()
    {
        for (int line = 0; line < SlotLaw.MaxLines; line++)
        {
            Assert.AreEqual(0, Pay(With(line, Maul, Maul, Branch, Maul, Maul), line), $"line {line}");
            Assert.AreEqual(_set.Symbols[Maul].pay3, Pay(With(line, Maul, Maul, Maul, Branch, Maul), line), $"line {line}");
            Assert.AreEqual(0, Pay(With(line, Branch, Maul, Maul, Maul, Maul), line), $"line {line} from the second reel");
        }
    }

    [Test]
    public void AScatterBreaksALineAndDoesNotDependOnPlace()
    {
        Assert.AreEqual(0, Pay(With(Middle, Maul, Maul, Torch, Maul, Maul), Middle));
        Assert.AreEqual(0, Pay(With(Middle, Torch, Torch, Torch, Torch, Torch), Middle));

        for (int a = 0; a < SlotLaw.Cells; a++)
        for (int b = a + 1; b < SlotLaw.Cells; b++)
        {
            byte[] two = Blank();
            two[a] = two[b] = Torch;
            Assert.AreEqual(1, SlotLaw.Games(two, in _set));
            for (int c = b + 1; c < SlotLaw.Cells; c++)
            {
                byte[] three = (byte[])two.Clone();
                three[c] = Torch;
                Assert.AreEqual(1 + _set.FreeGames, SlotLaw.Games(three, in _set));
            }
        }
    }

    [Test]
    public void ScattersOfAFreeGameGiveNothing()
    {
        byte[] first = With(Middle, Torch, Torch, Torch);
        var grids = new byte[SlotLaw.MaxGrids * SlotLaw.Cells];
        for (int g = 0; g < SlotLaw.MaxGrids; g++) first.CopyTo(grids, g * SlotLaw.Cells);

        Assert.AreEqual(0, Win(grids, 1, 1, out int played));
        Assert.AreEqual(1 + _set.FreeGames, played);
    }

    [Test]
    public void TheTopWinStopsTheFreeGames()
    {
        var grids = new byte[(1 + _set.FreeGames) * SlotLaw.Cells];
        With(Bottom, Torch, Torch, Torch).CopyTo(grids, 0);
        for (int g = 1; g <= _set.FreeGames; g++) With(Middle, Maul, Maul, Maul, Maul, Maul).CopyTo(grids, g * SlotLaw.Cells);

        Assert.AreEqual(_set.TopWin * SlotLaw.Cost(1, 7), Win(grids, 1, 7, out int played));
        Assert.AreEqual(3, played, "40 and 40 reach 50");
    }

    [Test]
    public void OnlyTheOfferedLinesAndCoinsAreLegal()
    {
        for (int lines = -1; lines <= 10; lines++)
            Assert.AreEqual(lines == 1 || lines == 3 || lines == 5 || lines == 9, SlotLaw.IsLegal(lines, 1, in _set), $"{lines} lines");
        Assert.IsFalse(SlotLaw.IsLegal(1, 0, in _set));
        Assert.IsFalse(SlotLaw.IsLegal(1, -5, in _set));
        Assert.IsTrue(SlotLaw.IsLegal(1, _set.MaxCoins, in _set));
        Assert.IsFalse(SlotLaw.IsLegal(1, _set.MaxCoins + 1, in _set));
        Assert.AreEqual(45, SlotLaw.Cost(9, 5));
    }

    // Every outcome of the five cells of a line, by its chance.
    private double Enumerate(int line)
    {
        double total = 0d, sum = 0d;
        foreach (SlotSymbol symbol in _set.Symbols) total += symbol.weight;
        var grid = new byte[SlotLaw.Cells];
        for (int code = 0; code < 1 << (3 * SlotLaw.Reels); code++)
        {
            double chance = 1d;
            for (int reel = 0; reel < SlotLaw.Reels; reel++)
            {
                int symbol = code >> (3 * reel) & 7;
                grid[SlotLaw.CellOf(line, reel)] = (byte)symbol;
                chance *= _set.Symbols[symbol].weight / total;
            }
            sum += chance * Pay(grid, line);
        }
        return sum;
    }

    [TestCase(1)]
    [TestCase(3)]
    [TestCase(5)]
    [TestCase(9)]
    public void TheExactReturnIsNinetyFourHundredthsForAnyNumberOfLines(int lines)
    {
        var noFree = new SlotSet(_set.Symbols, 0, _set.TopWin, _set.MaxCoins);
        double sum = 0d;
        for (int line = 0; line < lines; line++) sum += Enumerate(line);

        Assert.AreEqual(SlotLaw.Return(in noFree), sum / lines, 1e-9);
        Assert.AreEqual(0.94, SlotLaw.Return(in _set), 0.005);
    }

    [Test]
    [Category("Performance")]
    public void ASpinAllocatesNothing()
    {
        var rng = new Random(5u);
        AllocationAssert.Zero(() =>
        {
            Span<byte> grids = stackalloc byte[SlotLaw.MaxGrids * SlotLaw.Cells];
            SlotLaw.Play(9, 1, in _set, ref rng, grids, out _);
        }, 1000, "SlotLaw.Play");
    }
}
