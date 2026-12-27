using System.Globalization;
using Unity.Mathematics;

using TheRavine.EntityControl;

public enum ReasonQuantity : byte
{
    Factor,
    Flag,
    Warmth,
    Fraction,
    Seconds
}

public static class BodyReasonsView
{
    public const int MaxText = 40;
    private const float DisplayLimit = 9999f;
    private const string Dash = "-";

    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    private static readonly string[] CourtResults =
    {
        "принято", "тело недоступно", "тело погибло", "уже ухаживает", "нет гражданской колонии", "нет свободных мест", "мало энергии или здоровья",
    };

    private static readonly string[] BirthFailures =
    {
        "нет места", "резерв родителя", "резерв детёныша", "несовместимая пара", "не удалось родиться", "нежизнеспособность", "нет согласной пары",
    };

    public static ReasonQuantity QuantityOf(ReasonKind kind) => kind switch
    {
        ReasonKind.ColdWellFed or ReasonKind.ColdNight or ReasonKind.ColdFever or ReasonKind.ColdSeason or ReasonKind.ColdDrain => ReasonQuantity.Factor,
        ReasonKind.WarmthHere => ReasonQuantity.Warmth,
        ReasonKind.Hunger or ReasonKind.CourtAbility or ReasonKind.CourtReserve => ReasonQuantity.Fraction,
        ReasonKind.CourtResidence => ReasonQuantity.Seconds,
        _ => ReasonQuantity.Flag,
    };

    public static bool HasRow(ReasonKind kind) => kind != ReasonKind.WarmthHere;

    public static bool IsCondition(ReasonKind kind) => kind >= ReasonKind.Hunger;

    public static bool Refused(in Reason reason) => IsCondition(reason.Kind) && !reason.Met;

    public static string Label(ReasonKind kind) => kind switch
    {
        ReasonKind.ColdWellFed => "Коэффициент сытости",
        ReasonKind.ColdNight => "Влияние ночного холода",
        ReasonKind.ColdFever => "Влияние жара",
        ReasonKind.ColdSeason => "Влияние сезона",
        ReasonKind.ColdDrain => "Множитель расхода",
        ReasonKind.ReliefNest => "У гнезда",
        ReasonKind.ReliefShelter => "Под крышей",
        ReasonKind.WarmthHere => "Тепло в клетке",
        ReasonKind.Hunger => "Энергия и порог голода",
        ReasonKind.CourtColony => "В гражданской колонии",
        ReasonKind.CourtSlot => "Место в колонии",
        ReasonKind.CourtIdle => "Время ухаживания",
        ReasonKind.CourtAbility => "Энергия и здоровье для рождения",
        ReasonKind.CourtReserve => "Остаток после рождения",
        ReasonKind.CourtResidence => "Секунды у гнезда",
        _ => Dash,
    };

    public static string Source(ReasonKind kind)
    {
        string field = CreatureReasons.SourceField(kind);
        return field.Length == 0 ? Dash : field;
    }

    public static string Value(in Reason reason) => Format(QuantityOf(reason.Kind), reason.Value);

    public static bool HasLimit(ReasonKind kind) => IsCondition(kind) || QuantityOf(kind) == ReasonQuantity.Factor;

    public static string Limit(in Reason reason)
        => HasLimit(reason.Kind) ? Relation(reason.Kind) + " " + Format(QuantityOf(reason.Kind), reason.Threshold) : string.Empty;

    public static string State(in Reason reason) => IsCondition(reason.Kind) ? (reason.Met ? "да" : "нет") : string.Empty;

    public static int Key(ReasonQuantity quantity, float value)
    {
        float v = Clamp(value);
        return quantity switch
        {
            ReasonQuantity.Fraction => (int)math.round(v * 100f),
            ReasonQuantity.Factor => (int)math.round(v * 100f),
            ReasonQuantity.Warmth => (int)math.round(v * 10f),
            ReasonQuantity.Seconds => (int)math.round(v),
            _ => v >= 0.5f ? 1 : 0,
        };
    }

    public static string Format(ReasonQuantity quantity, float value)
    {
        if (!math.isfinite(value)) return Dash;
        float v = Clamp(value);
        return quantity switch
        {
            ReasonQuantity.Fraction => (v * 100f).ToString("0", Culture) + "%",
            ReasonQuantity.Factor => "x" + v.ToString("0.00", Culture),
            ReasonQuantity.Warmth => v.ToString("0.0", Culture),
            ReasonQuantity.Seconds => v.ToString("0", Culture) + " с",
            _ => v >= 0.5f ? "да" : "нет",
        };
    }

    public static string ColonyText(int colonyId) => colonyId < 0 ? "Нет" : ColonyPhenotype.Code(colonyId);

    public static string Percent(float fraction) => Format(ReasonQuantity.Fraction, fraction);

    public static string StatusText(BodyReadStatus status) => status switch
    {
        BodyReadStatus.RemoteOwner => "Тело недоступно · другой игрок",
        BodyReadStatus.Dead => "Тело недоступно · гибель",
        BodyReadStatus.NotReady => "Тело недоступно · загрузка",
        _ => string.Empty,
    };

    public static string CourtResultText(byte code)
    {
        if (code == CourtGate.NoReply) return "пока нет";
        return code < CourtResults.Length ? CourtResults[code] : "неизвестный код";
    }

    public static string BirthText(byte result, byte outcome)
    {
        if (result != (byte)CourtResult.Queued) return Dash;
        if (outcome == BirthOutcome.None) return "ожидание";
        if (outcome == BirthOutcome.Born) return "рождение";
        if (outcome == BirthOutcome.NotAttempted) return "попыток не было";
        return BirthOutcome.TryFailure(outcome, out var failure) && (int)failure < BirthFailures.Length ? BirthFailures[(int)failure] : "неизвестный код";
    }

    public static string Title => "Показатели тела";

    private static string Relation(ReasonKind kind) => kind switch
    {
        ReasonKind.ColdWellFed or ReasonKind.ColdNight or ReasonKind.ColdFever or ReasonKind.ColdSeason or ReasonKind.ColdDrain => "<=",
        ReasonKind.Hunger or ReasonKind.CourtAbility or ReasonKind.CourtReserve or ReasonKind.CourtResidence => ">=",
        ReasonKind.WarmthHere => ">",
        _ => "=",
    };

    private static float Clamp(float value) => math.clamp(value, -DisplayLimit, DisplayLimit);
}
