using TheRavine.EntityControl;

public readonly struct AdviceLine
{
    public readonly string Headline;
    public readonly string Advice;
    public readonly bool Alert;

    public AdviceLine(string headline, string advice, bool alert)
    {
        Headline = headline;
        Advice = advice;
        Alert = alert;
    }
}

// What a reading means for the body, in words. It reads the same rows as the calculation and adds nothing to them.
public static class BodyAdvice
{
    private const float NoLoss = 1.005f;

    public static AdviceLine Food(BodyReading reading)
    {
        if (!TryRow(reading, ReasonKind.Hunger, out Reason hunger) || hunger.Met)
            return new AdviceLine(Loc.Get("body.fullness"), Loc.Get("body.enough_energy"), false);
        return new AdviceLine(Loc.Get("body.hunger"), Loc.Get("body.time_to_eat_energy") + BodyReasonsView.Percent(hunger.Value) + Loc.Get("body.fullness_threshold") +
            BodyReasonsView.Percent(hunger.Threshold), true);
    }

    public static AdviceLine Warmth(BodyReading reading)
    {
        if (!TryRow(reading, ReasonKind.ColdDrain, out Reason drain) || drain.Value < NoLoss)
            return new AdviceLine(Loc.Get("body.no_extra_losses"), Sheltered(reading) ? Loc.Get("body.warm_here_even_at_night") : Loc.Get("body.nights_away_from_the_nest_cost"), false);

        string advice = string.Empty;
        if (Raises(reading, ReasonKind.ColdNight)) advice = Loc.Get("body.find_a_nest_or_shelter_for");
        if (Raises(reading, ReasonKind.ColdSeason)) advice = Join(advice, Loc.Get("body.winter_costs_more_energy"));
        if (Raises(reading, ReasonKind.ColdFever)) advice = Join(advice, Loc.Get("body.heat_drains_energy"));
        return new AdviceLine(Loc.Get("body.extra_losses") + BodyReasonsView.Format(ReasonQuantity.Factor, drain.Value), advice, true);
    }

    // What stands in the way: joining a colony first, then the conditions in the order the server checks them.
    public static AdviceLine Court(BodyReading reading, string key)
    {
        if (TryRow(reading, ReasonKind.CourtResidence, out Reason stay))
        {
            if (!stay.Met) return new AdviceLine(Loc.Get("body.cannot_court_yet"), Missing(in stay), false);
            if (TryRow(reading, ReasonKind.CourtSlot, out Reason slot) && !slot.Met)
                return new AdviceLine(Loc.Get("body.cannot_court_yet"), Missing(in slot), false);
        }
        for (var kind = ReasonKind.CourtColony; kind < ReasonKind.CourtResidence; kind++)
        {
            if (!TryRow(reading, kind, out Reason row) || row.Met) continue;
            return new AdviceLine(Loc.Get("body.cannot_court_yet"), Missing(in row), false);
        }
        return new AdviceLine(Loc.Get("body.ready_to_court"), key + Loc.Get("body.find_a_mate"), false);
    }

    // The last request and what came of it; empty before the first one.
    public static string Request(BodyReading reading)
    {
        if (reading.CourtResult == CourtGate.NoReply) return string.Empty;
        string text = Loc.Get("body.last_attempt") + BodyReasonsView.CourtResultText(reading.CourtResult);
        return reading.CourtResult == (byte)CourtResult.Queued
            ? text + Loc.Get("body.birth") + BodyReasonsView.BirthText(reading.CourtResult, reading.CourtOutcome)
            : text;
    }

    private static string Missing(in Reason row) => row.Kind switch
    {
        ReasonKind.CourtColony => Loc.Get("body.not_in_a_colony"),
        ReasonKind.CourtSlot => Loc.Get("body.colony_full"),
        ReasonKind.CourtIdle => Loc.Get("body.courtship_already_underway"),
        ReasonKind.CourtAbility => Loc.Get("body.too_little_energy_or_health_for"),
        ReasonKind.CourtReserve => Loc.Get("body.too_little_strength_would_remain_after"),
        ReasonKind.CourtResidence => Loc.Get("body.stay_near_the_nest_to_join") + BodyReasonsView.Value(in row) + Loc.Get("body.of") +
            BodyReasonsView.Format(ReasonQuantity.Seconds, row.Threshold),
        _ => string.Empty,
    };

    private static bool Sheltered(BodyReading reading)
        => TryRow(reading, ReasonKind.ReliefNest, out Reason nest) && nest.Met || TryRow(reading, ReasonKind.ReliefShelter, out Reason roof) && roof.Met;

    private static bool Raises(BodyReading reading, ReasonKind kind) => TryRow(reading, kind, out Reason row) && row.Value >= NoLoss;

    private static string Join(string a, string b) => a.Length == 0 ? b : a + ". " + b;

    private static bool TryRow(BodyReading reading, ReasonKind kind, out Reason row)
    {
        for (int i = 0; i < reading.Count && i < reading.Rows.Length; i++)
        {
            if (reading.Rows[i].Kind != kind) continue;
            row = reading.Rows[i];
            return true;
        }
        row = default;
        return false;
    }
}
