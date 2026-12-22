using System.Collections.Generic;
using Unity.Mathematics;
using Random = Unity.Mathematics.Random;

public enum CasinoVerb : byte { Info, Spin, Gamble }

public enum CasinoResult : byte { Ok, Closed, NotReady, Busy, Dead, NoPost, BadRequest, NoMoney, HouseEmpty, NoGamble }

// The slot machine of a trading post, rolled on the server: the bet goes to the treasury of the post's colony and the win comes
// out of it. A grid is three visible rows of five symbols; row zero of the array is the hidden row the reels spin in from.
public static class SlotMachine
{
    public const int Symbols = 12;
    public const int CellsPerGrid = (CasinoSlots.heightCasino - 1) * CasinoSlots.lengthCasino;
    private const int BetStep = 10;

    public static long Cost(int level, int bet) => (long)bet * level * level;

    public static bool IsLegal(int level, int bet, SimulationRules rules)
        => level >= 1 && level <= 3 && bet >= BetStep && bet % BetStep == 0 && bet <= rules.CasinoMaxBet;

    public static long Limit(long treasury, SimulationRules rules) => MoneyAccounts.Share(treasury, rules.CasinoMaxWinShare);

    // One spin with the free games it brings, every grid appended to grids when given. Returns the win before the house's limit.
    public static long Play(int level, int bet, CalculateWin lines, SimulationRules rules, ref Random rng, int[,] grid, List<byte> grids)
    {
        long won = 0;
        int free = 0, played = 0;
        while (true)
        {
            for (int i = 1; i < CasinoSlots.heightCasino; i++)
                for (int j = 0; j < CasinoSlots.lengthCasino; j++)
                {
                    grid[i, j] = rng.NextInt(Symbols);
                    grids?.Add((byte)grid[i, j]);
                }
            won += lines.Calculate(grid, (byte)level, bet);
            free += lines.CheckBonusGames(grid);
            if (free <= 0 || played >= rules.CasinoMaxFreeGames) break;
            free--;
            played++;
        }

        // Rounding by chance keeps the return of the factor at every bet.
        double scaled = won * (double)rules.CasinoPayoutFactor(level);
        long win = (long)math.floor(scaled);
        return rng.NextDouble() < scaled - win ? win + 1 : win;
    }

    // Takes the bet and pays the win, which never passes the limit shown before the bet.
    public static CasinoResult TrySpin(MoneyAccounts accounts, int player, int house, int level, int bet, CalculateWin lines,
        SimulationRules rules, ref Random rng, int[,] grid, List<byte> grids, out long win, out long limit)
    {
        win = 0;
        limit = Limit(accounts.BalanceOf(house), rules);
        if (player == house || !IsLegal(level, bet, rules)) return CasinoResult.BadRequest;
        if (limit <= 0) return CasinoResult.HouseEmpty;
        if (accounts.TryTransfer(player, house, Cost(level, bet), MoneyReason.Casino) != MoneyResult.Ok) return CasinoResult.NoMoney;

        win = math.min(Play(level, bet, lines, rules, ref rng, grid, grids), limit);
        if (win > 0) accounts.TryTransfer(house, player, win, MoneyReason.Casino);
        return CasinoResult.Ok;
    }

    // Twice the stake stays inside the limit of the treasury as it stood before the stake was paid out of it.
    public static bool CanGamble(MoneyAccounts accounts, int house, long stake, SimulationRules rules)
    {
        long treasury = accounts.BalanceOf(house);
        return stake > 0 && treasury >= stake && stake <= Limit(treasury + stake, rules) / 2;
    }

    // Double or nothing with the last win: a fair card, 1 or 2, against the house.
    public static CasinoResult TryGamble(MoneyAccounts accounts, int player, int house, ref long stake, int choice, SimulationRules rules,
        ref Random rng, out int card)
    {
        card = 0;
        long amount = stake;
        if (choice < 1 || choice > 2 || player == house || !CanGamble(accounts, house, amount, rules)) return CasinoResult.NoGamble;
        if (accounts.BalanceOf(player) < amount) return CasinoResult.NoMoney;

        card = rng.NextInt(1, 3);
        if (card == choice)
        {
            accounts.TryTransfer(house, player, amount, MoneyReason.Casino);
            stake = amount * 2;
        }
        else
        {
            accounts.TryTransfer(player, house, amount, MoneyReason.Casino);
            stake = 0;
        }
        return CasinoResult.Ok;
    }
}
