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
            return new AdviceLine("Сытость", "Энергии хватает", false);
        return new AdviceLine("Голод", "Пора поесть. Энергия " + BodyReasonsView.Percent(hunger.Value) + ", порог сытости " +
            BodyReasonsView.Percent(hunger.Threshold), true);
    }

    public static AdviceLine Warmth(BodyReading reading)
    {
        if (!TryRow(reading, ReasonKind.ColdDrain, out Reason drain) || drain.Value < NoLoss)
            return new AdviceLine("Дополнительных потерь нет", Sheltered(reading) ? "Здесь тепло даже ночью" : "Ночью вне гнезда уходит энергия", false);

        string advice = string.Empty;
        if (Raises(reading, ReasonKind.ColdNight)) advice = "На ночь найдите гнездо или крышу";
        if (Raises(reading, ReasonKind.ColdSeason)) advice = Join(advice, "Зимой уходит больше энергии");
        if (Raises(reading, ReasonKind.ColdFever)) advice = Join(advice, "Жар отнимает энергию");
        return new AdviceLine("Дополнительные потери " + BodyReasonsView.Format(ReasonQuantity.Factor, drain.Value), advice, true);
    }

    // What stands in the way: joining a colony first, then the conditions in the order the server checks them.
    public static AdviceLine Court(BodyReading reading, string key)
    {
        if (TryRow(reading, ReasonKind.CourtResidence, out Reason stay) && !stay.Met) return new AdviceLine("Ухаживание пока невозможно", Missing(in stay), false);
        for (var kind = ReasonKind.CourtColony; kind < ReasonKind.CourtResidence; kind++)
        {
            if (!TryRow(reading, kind, out Reason row) || row.Met) continue;
            return new AdviceLine("Ухаживание пока невозможно", Missing(in row), false);
        }
        return new AdviceLine("Можно ухаживать", key + " — искать пару", false);
    }

    // The last request and what came of it; empty before the first one.
    public static string Request(BodyReading reading)
    {
        if (reading.CourtResult == CourtGate.NoReply) return string.Empty;
        string text = "Последняя попытка — " + BodyReasonsView.CourtResultText(reading.CourtResult);
        return reading.CourtResult == (byte)CourtResult.Queued
            ? text + ", рождение — " + BodyReasonsView.BirthText(reading.CourtResult, reading.CourtOutcome)
            : text;
    }

    private static string Missing(in Reason row) => row.Kind switch
    {
        ReasonKind.CourtColony => "Тело не состоит в колонии",
        ReasonKind.CourtSlot => "В колонии нет свободных мест",
        ReasonKind.CourtIdle => "Ухаживание уже началось",
        ReasonKind.CourtAbility => "Для рождения мало энергии или здоровья",
        ReasonKind.CourtReserve => "После рождения останется слишком мало сил",
        ReasonKind.CourtResidence => "Чтобы вступить в колонию, побудьте у гнезда · " + BodyReasonsView.Value(in row) + " из " +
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
