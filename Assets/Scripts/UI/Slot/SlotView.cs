using System;

// Texts and states of the slot machine window. No elements here.
public static class SlotView
{
    public static string NoAnswer => Loc.Get("slot.machine_did_not_respond");

    public static readonly int[] LineChoices = { 1, 3, 5, 9 };

    public static string Refusal(CasinoResult result) => result switch
    {
        CasinoResult.Ok => string.Empty,
        CasinoResult.Closed => Loc.Get("slot.machines_disabled_in_this_world"),
        CasinoResult.Busy => Loc.Get("slot.machine_busy"),
        CasinoResult.Dead => Loc.Get("colony.body_dead"),
        CasinoResult.NoMachine => Loc.Get("slot.no_machine_nearby"),
        CasinoResult.TooFar => Loc.Get("slot.machine_too_far_away"),
        CasinoResult.BadRequest => Loc.Get("slot.bet_rejected"),
        CasinoResult.NoMoney => Loc.Get("market.insufficient_funds"),
        CasinoResult.HouseShort => Loc.Get("slot.insufficient_bank_funds"),
        _ => Loc.Get("slot.machine_unavailable"),
    };

    // Whether the answer names the house and what it covers: the server got as far as the machine.
    public static bool TellsHouse(CasinoResult result) => result is CasinoResult.Ok or >= CasinoResult.BadRequest;

    // The machine cannot be played from here any more, so the window has nothing to show.
    public static bool Closes(CasinoResult result) => result is CasinoResult.Dead or CasinoResult.NoMachine or CasinoResult.TooFar;

    // Why the spin is not offered now; empty when it is.
    public static string Reason(long cost, long balance, long maxCost, bool working)
    {
        if (working) return Refusal(CasinoResult.Busy);
        if (cost > balance) return Refusal(CasinoResult.NoMoney);
        return cost > maxCost ? Loc.Get("slot.bet_limit_2") + maxCost.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
    }

    // What a run of a symbol brings at these coins on the line.
    public static long Pay(in SlotSymbol symbol, int run, int coins) => (long)symbol.Pay(run) * coins;

    // A win is told beside what it cost, so a small one does not read as a gain.
    public static string Outcome(long win, long cost, int freeGames)
        => string.Concat(win > 0 ? Loc.Get("slot.winnings") + win.ToString(System.Globalization.CultureInfo.InvariantCulture) : Loc.Get("slot.no_win"), Loc.Get("slot.bet_2"), cost.ToString(System.Globalization.CultureInfo.InvariantCulture), freeGames > 0 ? ", " + Free(freeGames) : string.Empty);

    public static string FreeGame(int game, int of) => string.Concat(Loc.Get("slot.free_spin"), game.ToString(System.Globalization.CultureInfo.InvariantCulture), Loc.Get("body.of"), of.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public static string Free(int games) => Loc.Get("slot.free_spins") + games;

    public static string House(int colony) => colony > 0 ? Loc.Get("colony.colony") + ColonyPhenotype.Code(colony) : Loc.Get("slot.treasury");

    public static string ReturnText(in SlotSet set)
        => string.Concat(Loc.Get("slot.average_return_per_coins"), ((long)Math.Round(SlotLaw.Return(in set) * 100d)).ToString(System.Globalization.CultureInfo.InvariantCulture));

    // What a symbol without pays does; empty for a plain one.
    public static string RoleText(SlotRole role, in SlotSet set) => role switch
    {
        SlotRole.Wild => Loc.Get("slot.replaces_any_prize_symbol"),
        SlotRole.Scatter => string.Concat(SlotLaw.ScattersForFree.ToString(System.Globalization.CultureInfo.InvariantCulture), Loc.Get("slot.anywhere"), Free(set.FreeGames)),
        _ => string.Empty,
    };
}
