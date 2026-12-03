using Unity.Mathematics;

public struct BirthPlan
{
    public bool Ok;
    public ColonyStats.BirthFailure Failure;
    public bool ChargeParent;
    public float EnergyCost;
    public float HealthCost;
    public uint ChildLoci;
    public GeneticParameters ChildGenes;
    public bool HasVitals;
    public float2 Vitals;
}

public static class BirthRule
{
    public static bool CheckParent(IBreeder parent, bool hasFreeSlot, SimulationRules rules, out ColonyStats.BirthFailure failure)
    {
        failure = ColonyStats.BirthFailure.Capacity;
        if (!hasFreeSlot) return false;

        float energyCost = parent.ReproduceEnergyCost;
        float healthCost = parent.ReproduceHealthCost;
        float reserve = rules.ReproductionTransferEnabled ? rules.BirthParentReserve : 0f;
        float remainingEnergy = parent.Stats.En - energyCost;
        float remainingHealth = parent.Stats.Hp - healthCost;
        if (!(remainingEnergy >= reserve * parent.Stats.MaxEnergy && remainingHealth >= reserve * parent.Stats.MaxHealth) ||
            (rules.ReproductionTransferEnabled && (remainingEnergy <= 0f || remainingHealth <= 0f)))
        {
            failure = ColonyStats.BirthFailure.ParentReserve;
            return false;
        }
        return true;
    }

    public static BirthPlan Resolve(IBreeder parent, IBreeder mate, bool declined, in EntityTuning baseTuning, SimulationRules rules)
    {
        var plan = new BirthPlan { EnergyCost = parent.ReproduceEnergyCost, HealthCost = parent.ReproduceHealthCost };

        if (mate == null && declined)
        {
            plan.Failure = ColonyStats.BirthFailure.NoConsent;
            return plan;
        }

        var parentVirology = parent.Virology;
        if (mate != null && parentVirology != null
            && parentVirology.Modifiers.CytoIncompat >= rules.CytoIncompatThreshold
            && mate.LineageId != parent.LineageId)
        {
            plan.Failure = ColonyStats.BirthFailure.Incompatibility;
            return plan;
        }

        if (rules.MateLociEnabled)
        {
            plan.ChildLoci = MateLoci.Mutate(mate != null ? MateLoci.Cross(parent.MateLoci, mate.MateLoci) : parent.MateLoci,
                rules.MateLocusMutation);
            float viability = MateLoci.Viability(MateLoci.Conflicts(plan.ChildLoci, rules.MateLociPairs), rules.MateConflictLethality);
            if (viability < 1f && RavineRandom.RangeFloat() >= viability)
            {
                plan.ChargeParent = true;
                plan.Failure = ColonyStats.BirthFailure.Inviable;
                return plan;
            }
        }

        var parentParams = parent.Genes;
        if (mate != null)
        {
            var mateParams = mate.Genes;
            GeneticParameters.Crossover(in parentParams, in mateParams, out plan.ChildGenes);
        }
        else plan.ChildGenes = parentParams.GetMutatedGeneticParameters();

        if (rules.ReproductionTransferEnabled)
        {
            var child = EntityTuning.Express(in baseTuning, in plan.ChildGenes, CasteModifiers.For(Caste.Worker));
            float2 limits = new(child.MaxEnergy, child.MaxHealth * rules.JuvenileHealthMul);
            if (!ColonyPopulation.TryBirthTransfer(new float2(plan.EnergyCost, plan.HealthCost), limits, rules, out float2 transferred))
            {
                plan.Failure = ColonyStats.BirthFailure.ChildReserve;
                return plan;
            }
            plan.HasVitals = true;
            plan.Vitals = transferred;
        }

        plan.Ok = true;
        return plan;
    }
}
