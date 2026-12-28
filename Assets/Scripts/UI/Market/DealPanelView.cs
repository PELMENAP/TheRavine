using System.Globalization;

// What the market panel shows of the deals: texts, what a row allows and the request a confirmation sends. No elements here.
public static class DealPanelView
{
    public const int MaxActions = 2;
    private const long MaxSponsor = 100000;
    private const long StartSponsor = 10;

    public static string TabName(DealTab tab) => tab switch
    {
        DealTab.Bounties => Loc.Get("market.bounties"),
        DealTab.Lessons => Loc.Get("market.lessons_and_news"),
        DealTab.Caravans => Loc.Get("market.caravans"),
        DealTab.Loans => Loc.Get("market.loans"),
        _ => Loc.Get("hints.exchange"),
    };

    // A tab exists only while its deals are on.
    public static bool Enabled(DealTab tab, SimulationRules rules) => tab switch
    {
        DealTab.Bounties => rules.BountiesEnabled,
        DealTab.Lessons => rules.KnowledgeTradeEnabled,
        DealTab.Caravans => rules.CaravansEnabled,
        DealTab.Loans => rules.LoansEnabled,
        _ => false,
    };

    // A lesson under way and bought news are the viewer's by their kind.
    public static bool IsOwn(in DealRow row)
        => (row.Flags & DealFlags.Own) != 0 || row.Kind == DealRowKind.Lesson || row.Kind == DealRowKind.NewsSale;

    // The same row across two packets.
    public static bool Same(in DealRow a, in DealRow b)
        => a.Kind == b.Kind && a.Id == b.Id && a.Party == b.Party && a.Subject == b.Subject && a.Aux == b.Aux;

    public static string Empty(bool own) => own ? Loc.Get("market.you_have_no_deals") : Loc.Get("market.no_open_deals");

    public static string Title(in DealRow row) => row.Kind switch
    {
        DealRowKind.Bounty => Loc.Format("market.colony_per_energy_unit", row.Party, Task(row.Subject), Number(row.Value)),
        DealRowKind.LessonOffer => Loc.Format("market.skill", row.Subject, Who(row.Party), row.Amount),
        DealRowKind.Lesson => Loc.Format("market.lesson_in_skill", row.Subject, Who(row.Party)),
        DealRowKind.NewsOffer => $"{Claim(row.Subject)} · {Who(row.Party)}, {row.Amount}",
        DealRowKind.NewsSale => Loc.Format("market.at", Claim(row.Subject), Number(row.X), Number(row.Z)),
        DealRowKind.Caravan => Loc.Format("market.colony_2", row.Party, row.Aux, Cargo(row.Subject), Number(row.Value)),
        DealRowKind.CaravanQuote => Loc.Format("market.colony_sells", row.Party, Cargo(row.Subject), Number(row.Value)),
        DealRowKind.Loan => Loc.Format("market.colony_debt", Who(row.Party), row.Aux, row.Amount),
        DealRowKind.Borrower => Loc.Format("market.colony_risk", row.Party, Percent(row.Score)),
        _ => string.Empty,
    };

    // Price, risk and what returns when it fails.
    public static string Terms(in DealRow row) => row.Kind switch
    {
        DealRowKind.Bounty => Loc.Format("market.pay_per_energy_unit_delivered_remaining", Number(row.Value), row.Amount) +
            Loc.Format("market.balance_returns_to_the_client_in", Number(row.Seconds)),
        DealRowKind.LessonOffer => Loc.Format("market.price_up_to_level_nlessons_given", row.Amount, Number(row.Value), Number(row.Score)) +
            Loc.Get("market.practice_is_required_to_advance_if"),
        DealRowKind.Lesson => Loc.Format("market.price_up_to_level_held_n", row.Amount, Number(row.Value), row.Back) +
            Loc.Format("market.balance_returns_to_the_student_in", Number(row.Seconds)),
        DealRowKind.NewsOffer => Loc.Format("market.price_seller_trust_nreports_may_be", row.Amount, Percent(row.Score)) +
            Loc.Format("market.refund_of_if_nobody_on_your", row.Back),
        DealRowKind.NewsSale => Loc.Format("market.seller_trust_held_n", Percent(row.Score), row.Back) +
            Loc.Format("market.check_the_report_on_site_within", Number(row.Seconds)),
        DealRowKind.Caravan => Loc.Format("market.guards_guard_fund_held_n", Number(row.Score), row.Amount, row.Back) +
            Loc.Get("market.the_seller_is_paid_for_deliveries") +
            ((row.Flags & DealFlags.Returning) != 0 ? Loc.Get("market.ncaravan_returning") : string.Empty),
        DealRowKind.CaravanQuote => Loc.Format("market.price_for_nlosses_and_raids_are", row.Amount, Number(row.Value)) +
            Loc.Get("market.lost_cargo_is_refunded"),
        DealRowKind.Loan => Loc.Format("market.debt_second_instalment_rate_n", row.Amount, row.Back, Percent(row.Value)) +
            (row.Score > 0f ? Loc.Get("market.the_entire_treasury_covers_arrears") : Loc.Format("market.due_in_s", Number(row.Seconds))) +
            Loc.Get("market.nif_the_colony_dies_only_its"),
        DealRowKind.Borrower => Loc.Format("market.rate_risk_n", Percent(row.Value), Percent(row.Score)) +
            Loc.Format("market.repaid_overdue_n", row.Subject, row.Aux) +
            ((row.Flags & DealFlags.CanAct) != 0
                ? Loc.Get("market.the_second_instalment_is_paid_only")
                : Loc.Get("market.no_loans_needed_now")),
        _ => string.Empty,
    };

    // What the viewer may confirm on a row, first the usual one.
    public static int Actions(in DealRow row, DealVerb[] actions)
    {
        bool own = (row.Flags & DealFlags.Own) != 0;
        bool can = (row.Flags & DealFlags.CanAct) != 0;
        int n = 0;
        switch (row.Kind)
        {
            case DealRowKind.Bounty when own: actions[n++] = DealVerb.CancelBounty; break;
            case DealRowKind.LessonOffer: actions[n++] = own ? DealVerb.WithdrawLesson : DealVerb.BuyLesson; break;
            case DealRowKind.NewsOffer when !own: actions[n++] = DealVerb.BuyNews; break;
            case DealRowKind.Caravan:
                actions[n++] = DealVerb.SponsorGuard;
                if (row.Subject == (int)CargoKind.Food) actions[n++] = DealVerb.RaidCaravan;
                break;
            case DealRowKind.CaravanQuote: actions[n++] = DealVerb.OrderCaravan; break;
            case DealRowKind.Borrower when can: actions[n++] = DealVerb.Lend; break;
        }
        return n;
    }

    public static string ActionName(DealVerb verb) => verb switch
    {
        DealVerb.CancelBounty => Loc.Get("market.remove_bounty"),
        DealVerb.WithdrawLesson => Loc.Get("market.withdraw"),
        DealVerb.BuyLesson => Loc.Get("market.buy_lesson"),
        DealVerb.BuyNews => Loc.Get("market.buy_report"),
        DealVerb.SponsorGuard => Loc.Get("market.hire_guards"),
        DealVerb.RaidCaravan => Loc.Get("market.raid"),
        DealVerb.OrderCaravan => Loc.Get("market.order_caravan"),
        DealVerb.Lend => Loc.Get("market.lend"),
        _ => Loc.Get("menu.confirm"),
    };

    // The one number a row asks for before it can be confirmed.
    public static bool TryChoice(in DealRow row, out string name, out long min, out long max, out long start)
    {
        switch (row.Kind)
        {
            case DealRowKind.Caravan:
                (name, min, max, start) = (Loc.Get("market.coins"), 1, MaxSponsor, StartSponsor);
                return true;
            case DealRowKind.CaravanQuote:
                (name, min, max, start) = (Loc.Get("market.buyer"), 0, ColonyRegistry.MaxColonies - 1, row.Party == 0 ? 1 : 0);
                return true;
            case DealRowKind.Borrower when (row.Flags & DealFlags.CanAct) != 0:
                (name, min, max, start) = (Loc.Get("market.coins"), row.Back, row.Amount, row.Back);
                return true;
            default:
                (name, min, max, start) = (string.Empty, 0, 0, 0);
                return false;
        }
    }

    public static DealRequest Request(DealVerb verb, in DealRow row, long choice) => verb switch
    {
        DealVerb.CancelBounty => new DealRequest { Verb = verb, Target = row.Id },
        DealVerb.WithdrawLesson => new DealRequest { Verb = verb, Subject = row.Subject },
        DealVerb.BuyLesson => new DealRequest { Verb = verb, Target = row.Party, Subject = row.Subject },
        DealVerb.BuyNews => new DealRequest { Verb = verb, Target = row.Id },
        DealVerb.SponsorGuard => new DealRequest { Verb = verb, Target = row.Id, Amount = choice },
        DealVerb.RaidCaravan => new DealRequest { Verb = verb, Target = row.Id },
        DealVerb.OrderCaravan => new DealRequest
        {
            Verb = verb, Target = (int)choice, Amount = row.Party, Subject = row.Subject, Value = row.Value,
        },
        DealVerb.Lend => new DealRequest { Verb = verb, Target = row.Party, Amount = choice },
        _ => new DealRequest { Verb = DealVerb.Count },
    };

    public static string Answer(DealResult result) => result switch
    {
        DealResult.Ok => Loc.Get("market.done"),
        DealResult.Closed => Loc.Get("market.deals_disabled_in_this_world"),
        DealResult.Busy => Loc.Get("market.too_many_requests"),
        DealResult.Dead => Loc.Get("colony.body_dead"),
        DealResult.BadRequest => Loc.Get("market.invalid_terms"),
        DealResult.NoColony => Loc.Get("market.colony_not_found"),
        DealResult.NoMoney => Loc.Get("market.insufficient_funds"),
        DealResult.Full => Loc.Get("market.too_many_deals"),
        DealResult.NotFound => Loc.Get("market.deal_not_found"),
        DealResult.NotYours => Loc.Get("market.someone_else_s_deal"),
        DealResult.OwnDeal => Loc.Get("market.cannot_trade_with_yourself"),
        DealResult.TooFar => Loc.Get("market.too_far_away"),
        DealResult.NotEligible => Loc.Get("market.terms_unmet"),
        DealResult.NoGoods => Loc.Get("inventory.nothing_to_give"),
        DealResult.AlreadyKnown => Loc.Get("market.already_known"),
        DealResult.Sated => Loc.Get("market.stomach_full"),
        _ => Loc.Get("market.deals_unavailable"),
    };

    private static string Who(int account)
        => account == MoneyAccounts.Vault ? Loc.Get("market.treasury")
            : CodexAuthor.IsColony(account) ? Loc.Get("market.colony") + CodexAuthor.ColonyOf(account)
            : CodexAuthor.IsPlayer(account) ? Loc.Get("market.player") : Loc.Get("market.creature") + account;

    private static string Task(int kind) => kind == (int)TaskKind.BringFuel ? Loc.Get("market.fuel") : Loc.Get("guide.food_2");
    private static string Cargo(int kind) => kind == (int)CargoKind.Stone ? Loc.Get("market.stone") : Loc.Get("guide.food_2");
    private static string Claim(int kind) => kind == (int)NewsKind.Danger ? Loc.Get("market.dangerous_place") : Loc.Get("market.food_source");
    private static string Number(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    private static string Percent(float share) => Number(share * 100f) + "%";
}
