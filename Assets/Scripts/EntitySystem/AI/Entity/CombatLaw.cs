using Unity.Mathematics;

using TheRavine.EntityControl.Virology;

// The strength of a blow, one law for agents and players.
public static class CombatLaw
{
    public static float FrenzyMul(VirologyComponent virology, in SimulationRules.RulesFrame r)
        => 1f + (virology != null ? virology.Modifiers.Frenzy : 0f) * r.FrenzyDamageMul;

    // Read before the strike is paid for.
    public static float EnergyScale(StatsComponent stats, SimulationRules r)
        => math.max(math.saturate(stats.En / stats.MaxEnergy), r.AttackMinEnergyScale);

    public static float Damage(float attack, float frenzyMul, float energyScale, bool dashed, float groupBonus, int allies, SimulationRules r,
        in HeldThing held = default)
        => attack * held.StrikeMul * frenzyMul * energyScale * (dashed ? r.DashStrikeMul : 1f) * (1f + r.GroupAttackBonus * groupBonus * allies);

    // What the time of the hold makes of the blow.
    public static float ChargeMul(float held, bool dashed, bool weapon, SimulationRules r)
        => r.StrikeChargeEnabled ? math.lerp(r.ChargeMinMul, r.ChargeMaxMul, r.ChargeOf(dashed, weapon).ShareAfter(held)) : 1f;

    // Counts those who struck lately and clears the buffer.
    public static int CountAllies(EntityModel[] near, int found, EntityModel self, SimulationRules r)
    {
        int n = 0;
        for (int i = 0; i < found; i++)
        {
            var e = near[i];
            near[i] = null;
            if (e == null || ReferenceEquals(e, self) || e.SinceAction(EntityAction.Attack) > r.GroupAttackWindow) continue;
            n++;
        }
        return math.min(n, r.GroupAttackMaxCount);
    }
}
