using Unity.Mathematics;

// The one door from a request to the books, and from the books to the list a player reads.
public static class DealDesk
{
    public static DealResult Submit(WorldEconomy economy, ColonyRegistry colonies, in DealActor actor, in DealRequest request, double now,
        out int id, out long amount)
    {
        id = 0;
        amount = 0;
        if (economy == null || colonies == null) return DealResult.NotReady;
        if (!math.isfinite(request.Value) || !math.isfinite(request.X) || !math.isfinite(request.Z) || !math.isfinite(request.Seconds) ||
            request.Amount < 0) return DealResult.BadRequest;

        switch (request.Verb)
        {
            case DealVerb.FundBounty:
                return economy.Bounties.Fund(actor.Account, Colony(colonies, request.Target), (TaskKind)math.clamp(request.Subject, 0, byte.MaxValue),
                    request.Value, request.Amount, request.Seconds, now, out id);
            case DealVerb.CancelBounty:
                id = request.Target;
                return economy.Bounties.Cancel(actor.Account, request.Target, out amount);
            default:
                return DealResult.BadRequest;
        }
    }

    public static void Build(DealPacket packet, DealTab tab, WorldEconomy economy, ColonyRegistry colonies, in DealActor actor, double now)
    {
        packet.Reset(tab, economy.Accounts.BalanceOf(actor.Account));
        switch (tab)
        {
            case DealTab.Bounties:
                Bounties(packet, economy, actor.Account, now);
                break;
        }
    }

    // A bounty: Party the colony, Subject the task kind, Value the pay per unit, Amount what is left, Back what returns at expiry.
    private static void Bounties(DealPacket packet, WorldEconomy economy, int account, double now)
    {
        var board = economy.Bounties;
        for (int i = 0; i < board.Count; i++)
        {
            ref readonly var b = ref board.At(i);
            bool own = b.Funder == account;
            packet.Add(new DealRow
            {
                Kind = DealRowKind.Bounty, Flags = own ? DealFlags.Own | DealFlags.CanAct : DealFlags.None,
                Id = b.Id, Party = b.Colony, Subject = (int)b.Kind, Value = b.Rate, Amount = b.Remaining, Back = b.Remaining,
                Seconds = (float)math.max(b.Expires - now, 0d),
            });
        }
    }

    private static ColonyState Colony(ColonyRegistry colonies, int id) => colonies.TryGetById(id, out var colony) ? colony : null;
}
