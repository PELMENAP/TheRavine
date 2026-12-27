using System;

// Texts and states of the slot machine window. No elements here.
public static class SlotView
{
    public const string NoAnswer = "Автомат не ответил";

    public static readonly int[] LineChoices = { 1, 3, 5, 9 };

    public static string Refusal(CasinoResult result) => result switch
    {
        CasinoResult.Ok => string.Empty,
        CasinoResult.Closed => "Автоматы отключены в этом мире",
        CasinoResult.Busy => "Автомат занят",
        CasinoResult.Dead => "Тело погибло",
        CasinoResult.NoMachine => "Рядом нет автомата",
        CasinoResult.TooFar => "Автомат слишком далеко",
        CasinoResult.BadRequest => "Автомат не принимает ставку",
        CasinoResult.NoMoney => "Не хватает денег",
        CasinoResult.HouseShort => "В банке не хватает средств",
        _ => "Автомат пока недоступен",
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
        return cost > maxCost ? "Предел ставки " + maxCost.ToString() : string.Empty;
    }

    // What a run of a symbol brings at these coins on the line.
    public static long Pay(in SlotSymbol symbol, int run, int coins) => (long)symbol.Pay(run) * coins;

    // A win is told beside what it cost, so a small one does not read as a gain.
    public static string Outcome(long win, long cost, int freeGames)
        => string.Concat(win > 0 ? "Выигрыш " + win.ToString() : "Без выигрыша", ", ставка ", cost.ToString(), freeGames > 0 ? ", " + Free(freeGames) : string.Empty);

    public static string FreeGame(int game, int of) => string.Concat("Бесплатная игра ", game.ToString(), " из ", of.ToString());

    public static string Free(int games) => "бесплатных игр · " + games;

    public static string House(int colony) => colony > 0 ? "Колония " + ColonyPhenotype.Code(colony) : "Казна";

    public static string ReturnText(in SlotSet set)
        => string.Concat("Средний возврат из 100 монет · ", ((long)Math.Round(SlotLaw.Return(in set) * 100d)).ToString());

    // What a symbol without pays does; empty for a plain one.
    public static string RoleText(SlotRole role, in SlotSet set) => role switch
    {
        SlotRole.Wild => "Заменяет любой призовой символ",
        SlotRole.Scatter => string.Concat(SlotLaw.ScattersForFree.ToString(), " в любом месте · ", Free(set.FreeGames)),
        _ => string.Empty,
    };
}
