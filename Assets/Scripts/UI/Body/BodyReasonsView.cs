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
        "accepted", "body not available", "body dead", "already courting", "no civil colony", "no free slot", "not enough energy or health",
    };

    private static readonly string[] BirthFailures =
    {
        "no capacity", "parent reserve", "child reserve", "incompatible partner", "spawn failed", "inviable", "no consenting partner",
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
        ReasonKind.ColdWellFed => "Well-fed factor",
        ReasonKind.ColdNight => "Night exposure factor",
        ReasonKind.ColdFever => "Fever factor",
        ReasonKind.ColdSeason => "Season factor",
        ReasonKind.ColdDrain => "Drain multiplier",
        ReasonKind.ReliefNest => "At nest",
        ReasonKind.ReliefShelter => "Under a roof",
        ReasonKind.WarmthHere => "Warmth in this cell",
        ReasonKind.Hunger => "Energy against hunger line",
        ReasonKind.CourtColony => "In a civil colony",
        ReasonKind.CourtSlot => "Free colony slot",
        ReasonKind.CourtIdle => "Court window open",
        ReasonKind.CourtAbility => "Energy and health against birth cost",
        ReasonKind.CourtReserve => "Reserve left after birth cost",
        ReasonKind.CourtResidence => "Seconds at a nest",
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

    public static string State(in Reason reason) => IsCondition(reason.Kind) ? (reason.Met ? "met" : "not met") : string.Empty;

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
            ReasonQuantity.Seconds => v.ToString("0", Culture) + " s",
            _ => v >= 0.5f ? "yes" : "no",
        };
    }

    public static string ColonyText(int colonyId) => colonyId < 0 ? "None" : ColonyPhenotype.Code(colonyId);

    public static string Percent(float fraction) => Format(ReasonQuantity.Fraction, fraction);

    public static string StatusText(BodyReadStatus status) => status switch
    {
        BodyReadStatus.RemoteOwner => "Body not available: remote owner",
        BodyReadStatus.Dead => "Body not available: dead",
        BodyReadStatus.NotReady => "Body not available: loading",
        _ => string.Empty,
    };

    public static string CourtResultText(byte code)
    {
        if (code == CourtGate.NoReply) return "none yet";
        return code < CourtResults.Length ? CourtResults[code] : "unknown code";
    }

    public static string BirthText(byte result, byte outcome)
    {
        if (result != (byte)CourtResult.Queued) return Dash;
        if (outcome == BirthOutcome.None) return "pending";
        if (outcome == BirthOutcome.Born) return "born";
        if (outcome == BirthOutcome.NotAttempted) return "not attempted";
        return BirthOutcome.TryFailure(outcome, out var failure) && (int)failure < BirthFailures.Length ? BirthFailures[(int)failure] : "unknown code";
    }

    public static string Title => "Body readings";

    private static string Relation(ReasonKind kind) => kind switch
    {
        ReasonKind.ColdWellFed or ReasonKind.ColdNight or ReasonKind.ColdFever or ReasonKind.ColdSeason or ReasonKind.ColdDrain => "<=",
        ReasonKind.Hunger or ReasonKind.CourtAbility or ReasonKind.CourtReserve or ReasonKind.CourtResidence => ">=",
        ReasonKind.WarmthHere => ">",
        _ => "=",
    };

    private static float Clamp(float value) => math.clamp(value, -DisplayLimit, DisplayLimit);
}
