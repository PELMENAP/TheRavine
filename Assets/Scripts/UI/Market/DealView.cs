using System.Globalization;

// The words of the deals: the same ones the terminal prints and the panel shows.
public static class DealView
{
    public static string Result(DealResult result) => result switch
    {
        DealResult.Ok => Loc.Get("body.accepted"),
        DealResult.Closed => Loc.Get("market.deals_disabled_in_this_world_2"),
        DealResult.Busy => Loc.Get("market.too_many_requests_2"),
        DealResult.Dead => Loc.Get("market.body_dead"),
        DealResult.BadRequest => Loc.Get("market.invalid_terms_2"),
        DealResult.NoColony => Loc.Get("market.no_such_colony"),
        DealResult.NoMoney => Loc.Get("market.insufficient_funds_2"),
        DealResult.Full => Loc.Get("market.too_many_open_deals"),
        DealResult.NotFound => Loc.Get("market.no_such_deal"),
        DealResult.NotYours => Loc.Get("market.someone_else_s_deal_2"),
        DealResult.OwnDeal => Loc.Get("market.cannot_trade_with_yourself_2"),
        DealResult.TooFar => Loc.Get("market.too_far_away_2"),
        DealResult.NotEligible => Loc.Get("market.terms_unmet_2"),
        DealResult.NoGoods => Loc.Get("market.nothing_to_give"),
        DealResult.AlreadyKnown => Loc.Get("market.already_known_2"),
        DealResult.Sated => Loc.Get("market.stomach_full_2"),
        _ => Loc.Get("market.deals_unavailable_2"),
    };

    public static string Verb(DealVerb verb) => verb switch
    {
        DealVerb.FundBounty => Loc.Get("market.bounty"),
        DealVerb.CancelBounty => Loc.Get("market.cancel_bounty"),
        DealVerb.OfferLesson => Loc.Get("market.offer_lesson"),
        DealVerb.WithdrawLesson => Loc.Get("market.withdraw_lesson"),
        DealVerb.BuyLesson => Loc.Get("market.lesson"),
        DealVerb.SellNews => Loc.Get("market.sell_report"),
        DealVerb.BuyNews => Loc.Get("market.buy_report_2"),
        DealVerb.OrderCaravan => Loc.Get("market.caravan_2"),
        DealVerb.SponsorGuard => Loc.Get("market.guard_contribution"),
        DealVerb.RaidCaravan => Loc.Get("market.caravan_raid"),
        DealVerb.Lend => Loc.Get("market.loan"),
        _ => Loc.Get("market.deal"),
    };

    public static string Answer(DealVerb verb, DealResult result, int id, long amount)
    {
        string number = id > 0 ? $" #{id}" : string.Empty;
        string money = result == DealResult.Ok && amount > 0 ? Loc.Format("market.coins_2", amount) : string.Empty;
        return $"{Verb(verb)}{number}: {Result(result)}{money}";
    }

    public static string Task(TaskKind kind) => kind == TaskKind.BringFuel ? Loc.Get("market.fuel") : Loc.Get("guide.food_2");

    public static string Number(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    // One line: what is offered, the terms and what returns when it fails.
    public static string Row(in DealRow row) => row.Kind switch
    {
        DealRowKind.Bounty => Loc.Format("market.colony_per_energy_unit_2", row.Id, row.Party, Task((TaskKind)row.Subject), Number(row.Value)) +
            Loc.Format("market.remaining_s_balance_returns_to_client", row.Amount, Number(row.Seconds), Own(row)),
        DealRowKind.LessonOffer => Loc.Format("market.teacher_skill_to_level_coins", row.Party, row.Subject, Number(row.Value), row.Amount) +
            (row.Score > 0f ? Loc.Format("market.lessons_given", Number(row.Score)) : string.Empty) +
            Loc.Format("market.unused_funds_return_to_student", Own(row)),
        DealRowKind.Lesson => Loc.Format("market.lesson_with_skill_to_level_coins", row.Id, row.Party, row.Subject, Number(row.Value), row.Amount) +
            Loc.Format("market.refund_s", row.Back, Number(row.Seconds)),
        DealRowKind.NewsOffer => Loc.Format("market.seller_trust_coins", row.Id, row.Party, Number(row.Score), Claim((NewsKind)row.Subject), row.Amount) +
            Loc.Format("market.refunded_if_unconfirmed", row.Back, Own(row)),
        DealRowKind.NewsSale => Loc.Format("market.bought_at", row.Id, Claim((NewsKind)row.Subject), Number(row.X), Number(row.Z)) +
            Loc.Format("market.trust_held_s", Number(row.Score), row.Back, Number(row.Seconds)),
        DealRowKind.Caravan => Loc.Format("market.caravan", row.Id, row.Party, row.Aux, Cargo((CargoKind)row.Subject), Number(row.Value)) +
            Loc.Format("market.guards_guard_fund_coins_held", Number(row.Score), row.Amount, row.Back, Number(row.X), Number(row.Z)) +
            ((row.Flags & DealFlags.Returning) != 0 ? Loc.Get("market.returning") : string.Empty) + Own(row),
        DealRowKind.CaravanQuote => Loc.Format("market.colony_sells_up_to_for_coins", row.Party, Cargo((CargoKind)row.Subject), Number(row.Value), row.Amount) +
            Loc.Get("market.undelivered_goods_refunded"),
        DealRowKind.Loan => Loc.Format("market.loan_colony_debt_rate", row.Id, Account(row.Party), row.Aux, row.Amount, Percent(row.Value)) +
            Loc.Format("market.second_instalment_due_in_s", row.Back, Number(row.Seconds)) + (row.Score > 0f ? Loc.Get("market.overdue") : string.Empty) +
            Loc.Get("market.outstanding_debt_is_lost_if_the") + Own(row),
        DealRowKind.Borrower => Loc.Format("market.colony_risk_rate", row.Party, Percent(row.Score), Percent(row.Value)) +
            Loc.Format("market.loans_repaid_overdue", row.Subject, row.Aux) + ((row.Flags & DealFlags.CanAct) != 0
                ? Loc.Format("market.borrowing_second_instalment_after_growth_or", row.Back, row.Amount)
                : Loc.Get("market.not_borrowing_now")),
        _ => string.Empty,
    };

    public static string Account(int account)
        => account == MoneyAccounts.Vault ? Loc.Get("market.vault")
            : CodexAuthor.IsColony(account) ? Loc.Format("market.colony_3", CodexAuthor.ColonyOf(account))
            : CodexAuthor.IsPlayer(account) ? Loc.Get("market.player") : Loc.Format("market.creature_2", account);

    public static string Percent(float share) => Number(share * 100f) + "%";

    public static string Cargo(CargoKind kind) => kind == CargoKind.Stone ? Loc.Get("market.stone") : Loc.Get("guide.food_2");

    public static string Claim(NewsKind kind) => kind == NewsKind.Danger ? Loc.Get("market.dangerous_place_2") : Loc.Get("market.food_source_2");

    public static string Empty(DealTab tab) => tab switch
    {
        DealTab.Bounties => Loc.Get("market.no_open_bounties"),
        DealTab.Lessons => Loc.Get("market.no_lessons_or_news"),
        DealTab.Caravans => Loc.Get("market.no_caravans_or_surplus"),
        DealTab.Loans => Loc.Get("market.no_loans_or_borrowers"),
        _ => Loc.Get("market.empty"),
    };

    private static string Own(in DealRow row) => (row.Flags & DealFlags.Own) != 0 ? Loc.Get("market.mine") : string.Empty;
}
