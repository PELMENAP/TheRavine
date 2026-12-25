using System;

// Texts and states of the slot machine window. No elements here.
public static class SlotView
{
    public const string NoAnswer = "The machine did not answer";

    public static readonly int[] LineChoices = { 1, 3, 5, 9 };

    public static string Refusal(CasinoResult result) => result switch
    {
        CasinoResult.Ok => string.Empty,
        CasinoResult.Closed => "Slot machines do not work in this world",
        CasinoResult.Busy => "The machine is working",
        CasinoResult.Dead => "The body is dead",
        CasinoResult.NoMachine => "No slot machine within reach",
        CasinoResult.TooFar => "The slot machine is too far",
        CasinoResult.BadRequest => "The machine does not take this bet",
        CasinoResult.NoMoney => "Not enough money",
        CasinoResult.HouseShort => "The house cannot cover this bet",
        _ => "The machine is not ready",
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
        return cost > maxCost ? "The house covers at most " + maxCost.ToString() : string.Empty;
    }

    // What a run of a symbol brings at these coins on the line.
    public static long Pay(in SlotSymbol symbol, int run, int coins) => (long)symbol.Pay(run) * coins;

    // A win is told beside what it cost, so a small one does not read as a gain.
    public static string Outcome(long win, long cost, int freeGames)
        => string.Concat(win > 0 ? "Won " + win.ToString() : "Nothing won", ", put in ", cost.ToString(), freeGames > 0 ? ", " + Free(freeGames) : string.Empty);

    public static string FreeGame(int game, int of) => string.Concat("Free game ", game.ToString(), " of ", of.ToString());

    public static string Free(int games) => games == 1 ? "1 free game" : games.ToString() + " free games";

    public static string House(int colony) => colony > 0 ? "Colony " + ColonyPhenotype.Code(colony) : "Vault";

    public static string ReturnText(in SlotSet set)
        => string.Concat("Of 100 coins it returns ", ((long)Math.Round(SlotLaw.Return(in set) * 100d)).ToString(), " on average.");

    // What a symbol without pays does; empty for a plain one.
    public static string RoleText(SlotRole role, in SlotSet set) => role switch
    {
        SlotRole.Wild => "Stands for any symbol that pays",
        SlotRole.Scatter => string.Concat(SlotLaw.ScattersForFree.ToString(), " anywhere: ", Free(set.FreeGames)),
        _ => string.Empty,
    };
}
