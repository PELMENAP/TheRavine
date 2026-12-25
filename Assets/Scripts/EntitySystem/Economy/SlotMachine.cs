using System;
using Random = Unity.Mathematics.Random;

public enum CasinoVerb : byte { Info, Spin }

public enum CasinoResult : byte { Ok, Closed, NotReady, Busy, Dead, NoMachine, TooFar, BadRequest, NoMoney, HouseShort }

// The money of a spin: the cost goes to the house of the machine and the win comes out of it. Any account plays the same way; the game
// itself is SlotLaw.
public static class SlotMachine
{
    // The greatest cost whose top win the house still covers out of its share.
    public static long MaxCost(long balance, SimulationRules rules) => MoneyAccounts.Share(balance, rules.SlotMaxWinShare) / rules.Slot.TopWin;

    // Takes the cost and pays the win, or refuses and moves nothing. grids has room for SlotLaw.MaxGrids grids.
    public static CasinoResult TrySpin(MoneyAccounts accounts, int player, int house, int lines, int coins, SimulationRules rules,
        ref Random rng, Span<byte> grids, out long win, out int played)
    {
        win = 0;
        played = 0;
        SlotSet set = rules.Slot;
        if (player == house || !SlotLaw.IsLegal(lines, coins, in set)) return CasinoResult.BadRequest;
        long cost = SlotLaw.Cost(lines, coins);
        if (accounts.BalanceOf(player) < cost) return CasinoResult.NoMoney;
        if (cost > MaxCost(accounts.BalanceOf(house), rules)) return CasinoResult.HouseShort;
        if (accounts.TryTransfer(player, house, cost, MoneyReason.Casino) != MoneyResult.Ok) return CasinoResult.NoMoney;

        win = SlotLaw.Play(lines, coins, in set, ref rng, grids, out played);
        if (win > 0) accounts.TryTransfer(house, player, win, MoneyReason.Casino);
        return CasinoResult.Ok;
    }
}
