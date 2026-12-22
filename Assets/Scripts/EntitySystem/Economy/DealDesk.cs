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
            case DealVerb.OfferLesson:
                return economy.Lessons.Offer(actor.Account, request.Subject, request.Amount);
            case DealVerb.WithdrawLesson:
                return economy.Lessons.Withdraw(actor.Account, request.Subject);
            case DealVerb.BuyLesson:
                return economy.Lessons.Buy(actor.Account, request.Target, request.Subject, now, out id, out amount);
            case DealVerb.SellNews:
                return economy.News.Post(actor.Account, (NewsKind)math.clamp(request.Subject, 0, byte.MaxValue), new float2(request.X, request.Z),
                    request.Amount, now, out id);
            case DealVerb.BuyNews:
                return economy.News.Buy(actor.Account, request.Target, now, out id, out amount);
            case DealVerb.OrderCaravan:
            {
                var kind = (CargoKind)math.clamp(request.Subject, 0, byte.MaxValue);
                if (kind >= CargoKind.Count) return DealResult.BadRequest;
                amount = economy.CargoQuote(kind, math.min(request.Value, economy.Caravans.MaxCargo(kind)));
                if (amount <= 0) return DealResult.BadRequest;
                return economy.Caravans.Order(actor.Account, Colony(colonies, request.Target), Colony(colonies, (int)request.Amount),
                    kind, request.Value, amount, out id);
            }
            case DealVerb.SponsorGuard:
                id = request.Target;
                amount = request.Amount;
                return economy.Caravans.Sponsor(actor.Account, request.Target, request.Amount);
            case DealVerb.Lend:
                amount = request.Amount;
                return economy.Loans.Lend(actor.Account, Colony(colonies, request.Target), request.Amount, out id);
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
            case DealTab.Lessons:
                Lessons(packet, economy, in actor, now);
                News(packet, economy, actor.Account, now);
                break;
            case DealTab.Caravans:
                Caravans(packet, economy, colonies, actor.Account);
                break;
            case DealTab.Loans:
                Loans(packet, economy, colonies, actor.Account);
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

    // A lesson: Party the other side, Subject the skill, Value the level it stops at, Amount the price, Back what returns unearned.
    // An offer's Score is the record of its teacher; a creature near the viewer offers the skill it can teach the viewer best.
    private static void Lessons(DealPacket packet, WorldEconomy economy, in DealActor actor, double now)
    {
        var book = economy.Lessons;
        var world = book.World;
        for (int i = 0; i < book.Count; i++)
        {
            ref readonly var l = ref book.At(i);
            if (l.Student != actor.Account && l.Teacher != actor.Account) continue;
            packet.Add(new DealRow
            {
                Kind = DealRowKind.Lesson, Flags = DealFlags.Own, Id = l.Id,
                Party = l.Student == actor.Account ? l.Teacher : l.Student, Subject = l.Skill, Value = l.Cap, Amount = l.Price, Back = l.Held,
                Seconds = (float)math.max(l.Expires - now, 0d),
            });
        }
        for (int i = 0; i < book.OfferCount; i++)
        {
            ref readonly var o = ref book.OfferAt(i);
            bool own = o.Teacher == actor.Account;
            packet.Add(new DealRow
            {
                Kind = DealRowKind.LessonOffer, Flags = own ? DealFlags.Own | DealFlags.CanAct : DealFlags.CanAct,
                Party = o.Teacher, Subject = o.Skill, Value = world != null ? book.CapFor(world.Level(o.Teacher, o.Skill)) : 0f,
                Amount = o.Price, Back = o.Price,
            });
        }
        if (world != null) Teachers(packet, book, world, actor.Account);
    }

    private static void Teachers(DealPacket packet, LessonBook book, ILessonWorld world, int viewer)
    {
        if (!world.TryPosition(viewer, out float2 here)) return;
        var near = new int[8];
        int found = world.Nearby(here, SimulationRules.Active.LessonRadius, near);
        for (int i = 0; i < found; i++)
        {
            int skill = -1;
            float gap = 0f;
            for (int k = 0; k < world.SkillCount; k++)
            {
                float open = book.CapFor(world.Level(near[i], k)) - world.Level(viewer, k);
                if (!(open > gap) || !world.CanLearn(viewer, k)) continue;
                gap = open;
                skill = k;
            }
            if (skill < 0) continue;
            long price = book.PriceOf(near[i], skill);
            packet.Add(new DealRow
            {
                Kind = DealRowKind.LessonOffer, Flags = DealFlags.CanAct, Party = near[i], Subject = skill,
                Value = book.CapFor(world.Level(near[i], skill)), Score = book.RecordOf(near[i]), Amount = price, Back = price,
            });
        }
    }

    // A claim on offer hides its place. Score is the trust in the seller, Back the half that returns when the claim does not hold.
    private static void News(DealPacket packet, WorldEconomy economy, int account, double now)
    {
        var market = economy.News;
        for (int i = 0; i < market.SaleCount; i++)
        {
            ref readonly var s = ref market.SaleAt(i);
            if (s.Buyer != account) continue;
            packet.Add(new DealRow
            {
                Kind = DealRowKind.NewsSale, Flags = DealFlags.Own, Id = s.Id, Party = s.Seller, Subject = (int)s.Kind,
                Score = market.Trust(s.Seller), Back = s.Held, X = s.Position.x, Z = s.Position.y,
                Seconds = (float)math.max(s.Deadline - now, 0d),
            });
        }
        for (int i = 0; i < market.OfferCount; i++)
        {
            ref readonly var o = ref market.OfferAt(i);
            bool own = o.Seller == account;
            packet.Add(new DealRow
            {
                Kind = DealRowKind.NewsOffer, Flags = own ? DealFlags.Own : DealFlags.CanAct, Id = o.Id, Party = o.Seller,
                Subject = (int)o.Kind, Score = market.Trust(o.Seller), Amount = o.Price, Back = o.Price - o.Price / 2,
                Seconds = (float)math.max(o.Expires - now, 0d),
            });
        }
    }

    // A caravan: Party the seller, Aux the buyer, Value the cargo, Score its guards, Amount the guard fund, Back the price held.
    // A quote: Party a colony with a surplus, Value how much it spares, Amount what that costs.
    private static void Caravans(DealPacket packet, WorldEconomy economy, ColonyRegistry colonies, int account)
    {
        var trade = economy.Caravans;
        for (int i = 0; i < trade.Count; i++)
        {
            var c = trade.At(i);
            var flags = DealFlags.CanAct;
            if (c.Payer == account) flags |= DealFlags.Own;
            if (c.Returning) flags |= DealFlags.Returning;
            packet.Add(new DealRow
            {
                Kind = DealRowKind.Caravan, Flags = flags, Id = c.Id, Party = c.Seller, Aux = c.Buyer, Subject = (int)c.Kind,
                Value = c.Cargo, Score = c.GuardCount, Amount = c.Fund, Back = c.Price, X = c.Position.x, Z = c.Position.y,
            });
        }
        if (!SimulationRules.Active.CaravansEnabled) return;
        for (int i = 0; i < colonies.Count; i++)
            for (var kind = CargoKind.Food; kind < CargoKind.Count; kind++)
            {
                float spare = math.min(trade.Surplus(colonies[i], kind), trade.MaxCargo(kind));
                if (!(spare >= 1f)) continue;
                long price = economy.CargoQuote(kind, spare);
                packet.Add(new DealRow
                {
                    Kind = DealRowKind.CaravanQuote, Flags = DealFlags.CanAct, Party = colonies[i].ColonyId, Subject = (int)kind,
                    Value = spare, Amount = price, Back = price,
                });
            }
    }

    // A loan: Party the lender, Aux the borrower, Amount what is owed, Back the second part, Value the rate, Score above zero once overdue.
    // A colony: Party the colony, Score its risk, Value the rate, Subject loans repaid, Aux loans overdue, Amount what may be lent.
    private static void Loans(DealPacket packet, WorldEconomy economy, ColonyRegistry colonies, int account)
    {
        var book = economy.Loans;
        var rules = SimulationRules.Active;
        for (int i = 0; i < book.Count; i++)
        {
            var loan = book.At(i);
            if (loan.Settled) continue;
            packet.Add(new DealRow
            {
                Kind = DealRowKind.Loan, Flags = !loan.Away && loan.Lender == account ? DealFlags.Own : DealFlags.None, Id = loan.Id,
                Party = loan.Lender, Aux = loan.Borrower, Value = loan.Rate, Score = loan.Defaulted ? 1f : 0f, Amount = loan.Owed,
                Back = loan.Second, Seconds = math.max(rules.LoanDueSeconds - loan.Age, 0f),
            });
        }
        if (!rules.LoansEnabled) return;
        for (int i = 0; i < colonies.Count; i++)
        {
            var colony = colonies[i];
            if (colony.IsWild || colony.MemberCount <= 0) continue;
            bool eligible = book.Eligible(colony);
            var history = book.History(colony.ColonyId);
            if (!eligible && history.Taken == 0) continue;
            float risk = book.Risk(colony);
            packet.Add(new DealRow
            {
                Kind = DealRowKind.Borrower, Flags = eligible && book.Wants(colony) ? DealFlags.CanAct : DealFlags.None,
                Party = colony.ColonyId, Value = book.Rate(risk), Score = risk, Subject = history.Repaid, Aux = history.Defaulted,
                Amount = rules.LoanMaxAmount, Back = rules.LoanMinAmount,
                Seconds = eligible ? math.max(rules.LoanYoungSeconds - history.Age, 0f) : 0f,
            });
        }
    }

    private static ColonyState Colony(ColonyRegistry colonies, int id) => colonies.TryGetById(id, out var colony) ? colony : null;
}
