using Unity.Mathematics;

// Heritable trading habits of a colony.
public struct ColonyTradeGenes
{
    // Share of the treasury the colony does not spend.
    public float MoneyReserve;
    // How far from the reference price the greatest need moves its limit.
    public float PriceTolerance;
    // The risk up to which the colony agrees to lend; its creatures lend by it too.
    public float LendReadiness;

    public static ColonyTradeGenes Initial(SimulationRules rules)
    {
        float spread = math.saturate(rules.ColonyGenomeInitialSpread);
        return new ColonyTradeGenes
        {
            MoneyReserve   = Start(rules.TradeReserveRange.x, rules.TradeReserveRange.y, spread),
            PriceTolerance = Start(rules.TradeToleranceRange.x, rules.TradeToleranceRange.y, spread),
            LendReadiness  = Start(rules.TradeLendRange.x, rules.TradeLendRange.y, spread),
        };
    }

    public ColonyTradeGenes Inherited(SimulationRules rules)
    {
        float chance = math.saturate(rules.ColonyGenomeMutationChance);
        return new ColonyTradeGenes
        {
            MoneyReserve   = Mutate(MoneyReserve, rules.TradeReserveRange.x, rules.TradeReserveRange.y, rules.TradeReserveStep, chance),
            PriceTolerance = Mutate(PriceTolerance, rules.TradeToleranceRange.x, rules.TradeToleranceRange.y, rules.TradeToleranceStep, chance),
            LendReadiness  = Mutate(LendReadiness, rules.TradeLendRange.x, rules.TradeLendRange.y, rules.TradeLendStep, chance),
        };
    }

    private static float Start(float min, float max, float spread)
    {
        float mid = 0.5f * (min + max);
        return spread > 0f ? math.lerp(mid, RavineRandom.RangeFloat(min, max), spread) : mid;
    }

    private static float Mutate(float value, float min, float max, float step, float chance)
    {
        if (RavineRandom.RangeFloat() < chance) value += RavineRandom.RangeFloat(-1f, 1f) * step;
        return math.clamp(value, min, max);
    }
}
