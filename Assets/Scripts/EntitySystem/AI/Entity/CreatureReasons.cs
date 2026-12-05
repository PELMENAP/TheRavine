using System;
using Unity.Mathematics;

public enum ReasonKind : byte
{
    ColdWellFed,
    ColdNight,
    ColdFever,
    ColdSeason,
    ColdDrain,
    ReliefNest,
    ReliefShelter,
    WarmthHere,
    Hunger,
    CourtColony,
    CourtSlot,
    CourtIdle,
    CourtAbility,
    CourtReserve,
    CourtResidence
}

public struct Reason
{
    public ReasonKind Kind;
    public float Value;
    public float Threshold;
    public bool Met;
}

public struct ColdInput
{
    public float WellFed;
    public float Fever;
    public float Warmth;
    public bool Night;
    public bool AtNest;
    public bool Sheltered;
    public bool Winter;
    public bool Dormant;
}

public struct CourtInput
{
    public bool HasColony;
    public bool CivilColony;
    public bool FreeSlot;
    public bool Courting;
    public bool TransferEnabled;
    public float EnergyFraction;
    public float Energy;
    public float MaxEnergy;
    public float Health;
    public float MaxHealth;
    public float EnergyCost;
    public float HealthCost;
    public float Reserve;
    public float ResidenceSeconds;

    public static CourtInput Of(IBreeder breeder, bool freeSlot, float residenceSeconds, SimulationRules rules)
    {
        var stats = breeder.Stats;
        bool live = stats != null && !stats.IsDisposed;
        var colony = breeder.Colony;
        return new CourtInput
        {
            HasColony = colony != null,
            CivilColony = colony != null && !colony.IsWild,
            FreeSlot = freeSlot,
            Courting = breeder.IsCourting,
            TransferEnabled = rules.ReproductionTransferEnabled,
            EnergyFraction = CreatureCore.EnergyFraction(stats),
            Energy = live ? stats.En : 0f,
            MaxEnergy = live ? stats.MaxEnergy : 0f,
            Health = live ? stats.Hp : 0f,
            MaxHealth = live ? stats.MaxHealth : 0f,
            EnergyCost = breeder.ReproduceEnergyCost,
            HealthCost = breeder.ReproduceHealthCost,
            Reserve = BirthRule.ParentReserve(rules),
            ResidenceSeconds = residenceSeconds,
        };
    }
}

public static class CreatureReasons
{
    public const int ColdCount = 8;
    public const int HungerCount = 1;
    public const int CourtCount = 6;
    public const int Capacity = ColdCount + HungerCount + CourtCount;

    public static bool IsFactor(ReasonKind kind) => kind <= ReasonKind.ColdDrain;

    public static bool IsRelief(ReasonKind kind) => kind == ReasonKind.ReliefNest || kind == ReasonKind.ReliefShelter;

    public static string SourceField(ReasonKind kind) => kind switch
    {
        ReasonKind.ColdWellFed => "wellFedBasalReduction",
        ReasonKind.ColdNight => "nightOutsideDrainMul",
        ReasonKind.ColdFever => "feverDrainMul",
        ReasonKind.ColdSeason => "winterDrainMul",
        ReasonKind.ReliefShelter => "sheltersEnabled",
        ReasonKind.WarmthHere => "warmthDrawFraction",
        ReasonKind.Hunger => "stressHungerThreshold",
        ReasonKind.CourtReserve => "birthParentReserve",
        ReasonKind.CourtResidence => "colonyJoinSeconds",
        _ => string.Empty,
    };

    public static int FillCold(Span<Reason> into, in ColdInput c, in SimulationRules.RulesFrame r)
    {
        if (into.Length < ColdCount) return 0;
        bool exposed = CreatureCore.ExposedAtNight(c.Night, c.AtNest, c.Sheltered);
        float wellFed = CreatureCore.WellFedFactor(c.WellFed, in r);
        float night = CreatureCore.NightFactor(exposed, in r);
        float fever = CreatureCore.FeverFactor(c.Fever, in r);
        float season = CreatureCore.SeasonFactor(c.Winter, c.Dormant, in r);
        float drain = CreatureCore.EnvironmentDrainMul(c.WellFed, exposed, c.Fever, c.Winter, in r, c.Dormant);
        into[0] = Factor(ReasonKind.ColdWellFed, wellFed);
        into[1] = Factor(ReasonKind.ColdNight, night);
        into[2] = Factor(ReasonKind.ColdFever, fever);
        into[3] = Factor(ReasonKind.ColdSeason, season);
        into[4] = Factor(ReasonKind.ColdDrain, drain);
        into[5] = Flag(ReasonKind.ReliefNest, c.AtNest);
        into[6] = Flag(ReasonKind.ReliefShelter, c.Sheltered);
        into[7] = new Reason { Kind = ReasonKind.WarmthHere, Value = c.Warmth, Threshold = 0f, Met = c.Warmth > 0f };
        return ColdCount;
    }

    public static int FillHunger(Span<Reason> into, float energyFraction, in SimulationRules.RulesFrame r)
    {
        if (into.Length < HungerCount) return 0;
        into[0] = new Reason
        {
            Kind = ReasonKind.Hunger,
            Value = energyFraction,
            Threshold = r.StressHungerThreshold,
            Met = !CreatureCore.IsHungry(energyFraction, in r),
        };
        return HungerCount;
    }

    public static int FillCourt(Span<Reason> into, in CourtInput c, in SimulationRules.RulesFrame r)
    {
        int need = c.HasColony ? CourtCount - 1 : CourtCount;
        if (into.Length < need) return 0;
        into[0] = Flag(ReasonKind.CourtColony, c.CivilColony);
        into[1] = Flag(ReasonKind.CourtSlot, c.FreeSlot);
        into[2] = new Reason { Kind = ReasonKind.CourtIdle, Value = c.Courting ? 1f : 0f, Threshold = 0f, Met = !c.Courting };
        into[3] = new Reason
        {
            Kind = ReasonKind.CourtAbility,
            Value = math.min(Ratio(c.Energy, c.EnergyCost), Ratio(c.Health, c.HealthCost)),
            Threshold = 1f,
            Met = CreatureCore.CanReproduce(c.Energy, c.Health, c.EnergyCost, c.HealthCost),
        };
        into[4] = new Reason
        {
            Kind = ReasonKind.CourtReserve,
            Value = math.min(RemainingFraction(c.Energy, c.EnergyCost, c.MaxEnergy), RemainingFraction(c.Health, c.HealthCost, c.MaxHealth)),
            Threshold = c.Reserve,
            Met = BirthRule.ParentReserveHolds(c.Energy, c.MaxEnergy, c.Health, c.MaxHealth, c.EnergyCost, c.HealthCost, c.Reserve, c.TransferEnabled),
        };
        if (c.HasColony) return need;
        into[5] = new Reason
        {
            Kind = ReasonKind.CourtResidence,
            Value = c.ResidenceSeconds,
            Threshold = r.ColonyJoinSeconds,
            Met = NestResidence.Reached(c.ResidenceSeconds, r.ColonyJoinSeconds),
        };
        return need;
    }

    public static int Fill(Span<Reason> into, in ColdInput cold, float energyFraction, in CourtInput court, in SimulationRules.RulesFrame r)
    {
        int n = FillCold(into, in cold, in r);
        if (n == 0) return 0;
        n += FillHunger(into.Slice(n), energyFraction, in r);
        n += FillCourt(into.Slice(n), in court, in r);
        return n;
    }

    private static float Ratio(float value, float cost) => cost > 0f ? value / cost : 1f;

    private static float RemainingFraction(float value, float cost, float max) => max > 0f ? (value - cost) / max : 0f;

    private static Reason Factor(ReasonKind kind, float value) => new Reason { Kind = kind, Value = value, Threshold = 1f, Met = value <= 1f };

    private static Reason Flag(ReasonKind kind, bool on) => new Reason { Kind = kind, Value = on ? 1f : 0f, Threshold = 1f, Met = on };
}
