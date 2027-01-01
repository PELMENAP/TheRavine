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

    private static string[] CourtResults => CourtResultsCache.Value;
    private static readonly Loc.Cache<string[]> CourtResultsCache = new(() => new string[] {
        Loc.Get("body.accepted"), Loc.Get("body.body_unavailable"), Loc.Get("body.body_dead"), Loc.Get("body.already_courting"), Loc.Get("body.no_civic_colony"), Loc.Get("body.no_vacancies"), Loc.Get("body.low_energy_or_health"),
    });

    private static string[] BirthFailures => BirthFailuresCache.Value;
    private static readonly Loc.Cache<string[]> BirthFailuresCache = new(() => new string[] {
        Loc.Get("body.no_room"), Loc.Get("body.parent_reserve"), Loc.Get("body.offspring_reserve"), Loc.Get("body.incompatible_pair"), Loc.Get("body.birth_failed"), Loc.Get("body.not_viable"), Loc.Get("body.no_willing_mate"),
    });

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
        ReasonKind.ColdWellFed => Loc.Get("body.fullness_factor"),
        ReasonKind.ColdNight => Loc.Get("body.night_cold_effect"),
        ReasonKind.ColdFever => Loc.Get("body.heat_effect"),
        ReasonKind.ColdSeason => Loc.Get("body.season_effect"),
        ReasonKind.ColdDrain => Loc.Get("body.drain_multiplier"),
        ReasonKind.ReliefNest => Loc.Get("body.near_nest"),
        ReasonKind.ReliefShelter => Loc.Get("body.under_cover"),
        ReasonKind.WarmthHere => Loc.Get("body.cell_warmth"),
        ReasonKind.Hunger => Loc.Get("body.energy_and_hunger_threshold"),
        ReasonKind.CourtColony => Loc.Get("body.in_civic_colony"),
        ReasonKind.CourtSlot => Loc.Get("body.colony_vacancy"),
        ReasonKind.CourtIdle => Loc.Get("body.courtship_time"),
        ReasonKind.CourtAbility => Loc.Get("body.energy_and_health_for_birth"),
        ReasonKind.CourtReserve => Loc.Get("body.reserve_after_birth"),
        ReasonKind.CourtResidence => Loc.Get("body.seconds_near_nest"),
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

    public static string State(in Reason reason) => IsCondition(reason.Kind) ? (reason.Met ? Loc.Get("body.yes") : Loc.Get("body.no")) : string.Empty;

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
            ReasonQuantity.Seconds => v.ToString("0", Culture) + Loc.Get("body.s"),
            _ => v >= 0.5f ? Loc.Get("body.yes") : Loc.Get("body.no"),
        };
    }

    public static string ColonyText(int colonyId) => colonyId < 0 ? Loc.Get("body.none") : ColonyPhenotype.Code(colonyId);

    public static string Percent(float fraction) => Format(ReasonQuantity.Fraction, fraction);

    public static string StatusText(BodyReadStatus status) => status switch
    {
        BodyReadStatus.RemoteOwner => Loc.Get("body.body_unavailable_other_player"),
        BodyReadStatus.Dead => Loc.Get("body.body_unavailable_death"),
        BodyReadStatus.NotReady => Loc.Get("body.body_unavailable_loading"),
        _ => string.Empty,
    };

    public static string CourtResultText(byte code)
    {
        if (code == CourtGate.NoReply) return Loc.Get("body.none_yet");
        return code < CourtResults.Length ? CourtResults[code] : Loc.Get("body.unknown_code");
    }

    public static string BirthText(byte result, byte outcome)
    {
        if (result != (byte)CourtResult.Queued) return Dash;
        if (outcome == BirthOutcome.None) return Loc.Get("body.waiting");
        if (outcome == BirthOutcome.Born) return Loc.Get("body.birth_2");
        if (outcome == BirthOutcome.NotAttempted) return Loc.Get("body.no_attempts");
        return BirthOutcome.TryFailure(outcome, out var failure) && (int)failure < BirthFailures.Length ? BirthFailures[(int)failure] : Loc.Get("body.unknown_code");
    }

    public static string Title => Loc.Get("body.body_readings");

    private static string Relation(ReasonKind kind) => kind switch
    {
        ReasonKind.ColdWellFed or ReasonKind.ColdNight or ReasonKind.ColdFever or ReasonKind.ColdSeason or ReasonKind.ColdDrain => "<=",
        ReasonKind.Hunger or ReasonKind.CourtAbility or ReasonKind.CourtReserve or ReasonKind.CourtResidence => ">=",
        ReasonKind.WarmthHere => ">",
        _ => "=",
    };

    private static float Clamp(float value) => math.clamp(value, -DisplayLimit, DisplayLimit);
}
