using Unity.Mathematics;
using TheRavine.EntityControl.Virology;

public class TakeCommand : EntityCommand
{
    public TakeCommand(EntityModel model) : base(model) { }

    public override bool CanExecute()
        => model.Carrying < model.CarryCapacity * model.CarryFullFraction;

    public override bool CanExecute(in BrainDecision d)
        => d.Plan == PlanKind.Handle ? model.CanTakeThing || CanExecute()
         : d.Direction == (byte)DirectionKind.Object ? model.TryGetObjectTarget(d.Plan, out _) && !model.HasHeldObject : CanExecute();

    // Of the free choice only the side of the food means the food; any other side means the thing at hand.
    private bool TakesThing
    {
        get
        {
            if (decision.Plan != PlanKind.Handle) return decision.Direction == (byte)DirectionKind.Object;
            bool food = CanExecute() && model.CachedFoodValid && model.CachedFoodDistance <= SimulationRules.Frame.EatRange;
            return model.CanTakeThing && !(food && decision.Direction == (byte)DirectionKind.Food);
        }
    }

    protected override EntityCommandStatus OnBegin()
    {
        if (TakesThing) return model.TryTakeObject(decision.Plan) ? Complete() : Fail(ColonyStats.TakeFail.Kind);
        if (decision.Plan == PlanKind.Handle && !CanExecute()) return Fail(ColonyStats.TakeFail.NoFood);

        var r = SimulationRules.Active;
        var index = model.FoodIndex;
        if (index == null || !model.CachedFoodValid || model.CachedFoodDistance > r.EatRange) return Fail(ColonyStats.TakeFail.NoFood);

        long cell = model.CachedFoodCell;
        if (model.CachedFoodIsCell)
        {
            model.InvalidateCachedFood();
            return Fail(ColonyStats.TakeFail.Kind);
        }
        if (model.CachedFoodIsCritter && !model.TryHuntCritter(model.Colony != null ? model.Colony.ColonyId : 0, out cell))
        {
            model.InvalidateCachedFood();
            return Fail(ColonyStats.TakeFail.Claim, 0f);
        }
        if (!index.TryGetKind(cell, out FoodKind kind, out _) || kind == FoodKind.Large) return Fail(ColonyStats.TakeFail.Kind);

        model.InvalidateCachedFood();
        if (!index.TryClaim(cell, model, SimulationClock.TimeD, out var claim)) return Fail(ColonyStats.TakeFail.Claim, 0f);
        if (claim.Energy <= 0f) return Fail(ColonyStats.TakeFail.Claim);
        if (claim.Infected && index.TryTakePayload(cell, out var payload)) ViralPayloadPool.Release(ref payload);
        model.NoteFoodSite(ChunkFoodIndex.CellCenter(cell));
        model.Memory?.Collected(ChunkFoodIndex.CellCenter(cell), claim.Energy / math.max(SimulationRules.Frame.EatEnergyFood, math.EPSILON));
        model.NoteFoodTaken(cell);

        if (kind == FoodKind.Plant && model.Colony != null) model.Colony.ProducedFood += claim.Energy;
        model.Carry(claim.Energy);
        return Complete();
    }

    private EntityCommandStatus Fail(ColonyStats.TakeFail reason)
    {
        model.Colony?.Stats.RecordTakeFail(reason);
        return Fail();
    }

    private EntityCommandStatus Fail(ColonyStats.TakeFail reason, float reward)
    {
        model.Colony?.Stats.RecordTakeFail(reason);
        return Fail(reward);
    }
}
