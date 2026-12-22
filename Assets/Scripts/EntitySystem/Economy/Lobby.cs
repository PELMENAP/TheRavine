using System;
using Unity.Mathematics;

public enum LobbyAction : byte { Propose, Support, Oppose }

public enum LobbyResult : byte { Accepted, NotReady, Busy, Dead, NoColony, BadRequest, OfferTooLow, NoMoney, StorageTooLow, Refused }

// Money offered to a civil colony for an act in the codex. Money never becomes support: the colony that accepts acts as author
// and pays with its own energy, and it accepts only what buys that energy back with its margin on top.
public static class Lobby
{
    // What a colony asks for spending so much energy: the food that would return it at today's price, plus the margin.
    public static long Price(float energy, long foodPrice, float foodEnergy, float margin)
        => (long)math.ceil(math.max(energy, 0f) / (double)foodEnergy * foodPrice * (1d + math.max(margin, 0f)));

    // The cheapest plant food as the exchange quotes it, its base price before the first quote; 0 when no plant food is traded.
    public static long FoodPrice(WorldEconomy economy, SimulationRules rules, Func<int, bool> isPlantFood)
    {
        long best = 0;
        for (int i = 0; i < rules.EconomyGoodCount; i++)
        {
            if (!isPlantFood(rules.GoodAt(i).objectId)) continue;
            long price = economy.Maker.Reference(i);
            if (price <= 0) price = rules.GoodAt(i).basePrice;
            if (price > 0 && (best == 0 || price < best)) best = price;
        }
        return best;
    }

    // target is a law id for Support and an axis for Oppose; delta is the law of Propose. Money and the act happen together
    // or not at all. asked is what the colony wanted, error why the codex refused.
    public static LobbyResult TryOffer(WorldEconomy economy, WorldCodexService codex, ColonyState colony, int payer, LobbyAction action,
        int target, ReadOnlySpan<float> delta, float energy, long offer, long foodPrice, float foodEnergy, SimulationRules rules,
        out long asked, out int lawId, out CodexError error)
    {
        asked = 0;
        lawId = 0;
        error = CodexError.None;
        if (economy == null || codex == null || foodPrice <= 0 || !(foodEnergy > 0f)) return LobbyResult.NotReady;
        if (colony == null || colony.IsWild || colony.MemberCount <= 0 || colony.Nest == null) return LobbyResult.NoColony;

        float spent = action == LobbyAction.Propose ? rules.CodexProposeCost : energy;
        int account = WorldEconomy.AccountOf(colony);
        if (action > LobbyAction.Oppose || offer < 1 || !math.isfinite(spent) || spent < 0f || payer == account ||
            economy.Accounts.BalanceOf(account) > long.MaxValue - offer)
            return LobbyResult.BadRequest;

        asked = Price(spent, foodPrice, foodEnergy, colony.TradeGenes.PriceTolerance);
        if (offer < asked) return LobbyResult.OfferTooLow;
        if (economy.Accounts.BalanceOf(payer) < offer) return LobbyResult.NoMoney;
        if (colony.Nest.Storage - spent < rules.CodexMinColonyStore) return LobbyResult.StorageTooLow;

        int author = CodexAuthor.ForColony(colony.ColonyId);
        bool done = action switch
        {
            LobbyAction.Propose => codex.TryPropose(author, delta, out lawId, out error),
            LobbyAction.Support => codex.TryInvest(author, lawId = target, energy, out error),
            _ => codex.TryOppose(author, target, energy, out error),
        };
        if (!done)
        {
            lawId = 0;
            return LobbyResult.Refused;
        }

        economy.Accounts.TryTransfer(payer, account, offer, MoneyReason.Lobby);
        return LobbyResult.Accepted;
    }
}
