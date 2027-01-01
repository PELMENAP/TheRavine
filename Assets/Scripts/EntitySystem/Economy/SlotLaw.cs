using System;
using Random = Unity.Mathematics.Random;

public enum SlotRole : byte { Plain, Wild, Scatter }

// A symbol of the reels: the thing whose icon it shows, its share of the draws and what three, four and five of it pay per coin of a line.
[Serializable]
public struct SlotSymbol
{
    public int objectId;
    public SlotRole role;
    public int weight;
    public int pay3;
    public int pay4;
    public int pay5;

    public int Pay(int run) => run switch { 3 => pay3, 4 => pay4, 5 => pay5, _ => 0 };
}

// What the rules say about the game.
public readonly struct SlotSet
{
    public readonly SlotSymbol[] Symbols;
    public readonly int FreeGames;
    public readonly int TopWin;
    public readonly int MaxCoins;

    public SlotSet(SlotSymbol[] symbols, int freeGames, int topWin, int maxCoins)
    {
        Symbols = symbols;
        FreeGames = freeGames;
        TopWin = topWin;
        MaxCoins = maxCoins;
    }
}

// The law of the slot machine: the server pays by it and the window marks lines by it. A grid is Rows by Reels symbols, row by row from the top;
// the grids of a spin follow one another, the first one paid for and the rest free.
public static class SlotLaw
{
    public const int Symbols = 8;
    public const int Rows = 3;
    public const int Reels = 5;
    public const int Cells = Rows * Reels;
    public const int MinRun = 3;
    public const int ScattersForFree = 3;
    public const int MaxFreeGames = 10;
    public const int MaxGrids = MaxFreeGames + 1;
    public const int MaxLines = 9;
    // The smallest stake there is.
    public const int MinLines = 1;
    public const int MinCoins = 1;

    // The row of every reel, line by line; the first lines are the ones played.
    private static readonly byte[] LineRows =
    {
        1, 1, 1, 1, 1,
        0, 0, 0, 0, 0,
        2, 2, 2, 2, 2,
        0, 1, 2, 1, 0,
        2, 1, 0, 1, 2,
        0, 0, 1, 2, 2,
        2, 2, 1, 0, 0,
        1, 0, 1, 2, 1,
        1, 2, 1, 0, 1,
    };

    // The cell of a line on a reel.
    public static int CellOf(int line, int reel) => LineRows[line * Reels + reel] * Reels + reel;

    public static long Cost(int lines, int coins) => (long)lines * coins;

    public static bool IsLegal(int lines, int coins, in SlotSet set)
        => lines is 1 or 3 or 5 or 9 && coins >= MinCoins && coins <= set.MaxCoins;

    // What a line of a grid pays per coin: the best plain symbol over the run of it and wilds from the left.
    public static int LinePay(ReadOnlySpan<byte> grid, int line, SlotSymbol[] symbols, out int run)
    {
        int best = 0;
        run = 0;
        for (int s = 0; s < symbols.Length; s++)
        {
            if (symbols[s].role != SlotRole.Plain) continue;
            int n = 0;
            while (n < Reels)
            {
                int cell = grid[CellOf(line, n)];
                if (cell != s && symbols[cell].role != SlotRole.Wild) break;
                n++;
            }
            int pay = symbols[s].Pay(n);
            if (pay <= best) continue;
            best = pay;
            run = n;
        }
        return best;
    }

    public static int Scatters(ReadOnlySpan<byte> grid, SlotSymbol[] symbols)
    {
        int n = 0;
        for (int i = 0; i < Cells; i++)
            if (symbols[grid[i]].role == SlotRole.Scatter) n++;
        return n;
    }

    // How many grids a spin has by its first one. Scatters of a free game give nothing.
    public static int Games(ReadOnlySpan<byte> first, in SlotSet set)
        => Scatters(first, set.Symbols) >= ScattersForFree ? 1 + set.FreeGames : 1;

    // The win of a whole spin over its grids. played counts the grids up to the one that reached the top win.
    public static long Settle(ReadOnlySpan<byte> grids, int lines, int coins, in SlotSet set, out int played)
    {
        int games = Math.Min(Games(grids, in set), grids.Length / Cells);
        long top = set.TopWin * Cost(lines, coins);
        long win = 0;
        for (played = 0; played < games && win < top; played++)
        {
            var grid = grids.Slice(played * Cells, Cells);
            for (int line = 0; line < lines; line++) win += (long)LinePay(grid, line, set.Symbols, out _) * coins;
        }
        return Math.Min(win, top);
    }

    // One spin. grids has room for MaxGrids grids; the first played of them are its outcome.
    public static long Play(int lines, int coins, in SlotSet set, ref Random rng, Span<byte> grids, out int played)
    {
        Roll(set.Symbols, ref rng, grids[..Cells]);
        int games = Games(grids, in set);
        for (int g = 1; g < games; g++) Roll(set.Symbols, ref rng, grids.Slice(g * Cells, Cells));
        return Settle(grids[..(games * Cells)], lines, coins, in set, out played);
    }

    private static void Roll(SlotSymbol[] symbols, ref Random rng, Span<byte> grid)
    {
        int total = Weight(symbols);
        for (int i = 0; i < grid.Length; i++)
        {
            int left = rng.NextInt(total), s = 0;
            while (left >= symbols[s].weight) left -= symbols[s++].weight;
            grid[i] = (byte)s;
        }
    }

    private static int Weight(SlotSymbol[] symbols)
    {
        int total = 0;
        for (int s = 0; s < symbols.Length; s++) total += symbols[s].weight;
        return total;
    }

    // The exact share of the cost that comes back on average before the top win, which only lowers it. It does not depend on the number
    // of lines: each costs the same and has the same chances.
    public static double Return(in SlotSet set)
    {
        var symbols = set.Symbols;
        double total = Weight(symbols), wild = 0d, scatter = 0d;
        for (int s = 0; s < symbols.Length; s++)
        {
            if (symbols[s].role == SlotRole.Wild) wild += symbols[s].weight / total;
            else if (symbols[s].role == SlotRole.Scatter) scatter += symbols[s].weight / total;
        }

        // Over the wilds a line starts with: then a scatter ends it, or a plain symbol goes on with it or wilds until a miss.
        double line = 0d, lead = 1d;
        for (int w = 0; w < Reels; w++, lead *= wild)
        {
            int wilds = WildPay(symbols, w);
            line += lead * scatter * wilds;
            for (int s = 0; s < symbols.Length; s++)
            {
                if (symbols[s].role != SlotRole.Plain) continue;
                double chance = symbols[s].weight / total, reach = lead * chance;
                for (int run = w + 1; run <= Reels; run++, reach *= chance + wild)
                    line += reach * (run == Reels ? 1d : 1d - chance - wild) * Math.Max(wilds, symbols[s].Pay(run));
            }
        }
        line += lead * WildPay(symbols, Reels);

        double few = 0d, ways = 1d;
        for (int k = 0; k < ScattersForFree; k++)
        {
            few += ways * Math.Pow(scatter, k) * Math.Pow(1d - scatter, Cells - k);
            ways = ways * (Cells - k) / (k + 1);
        }
        return line * (1d + (1d - few) * set.FreeGames);
    }

    // A run of wilds alone counts as the dearest symbol.
    private static int WildPay(SlotSymbol[] symbols, int run)
    {
        int best = 0;
        for (int s = 0; s < symbols.Length; s++)
            if (symbols[s].role == SlotRole.Plain) best = Math.Max(best, symbols[s].Pay(run));
        return best;
    }
}
