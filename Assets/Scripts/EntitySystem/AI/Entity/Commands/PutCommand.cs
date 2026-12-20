using Unity.Mathematics;

public class PutCommand : EntityCommand
{
    public PutCommand(EntityModel model) : base(model) { }

    public override bool CanExecute() => (model.Carrying > 0f || model.HeldIsFuel || model.HeldIsStone) && model.IsAtNest;

    protected override EntityCommandStatus OnBegin()
    {
        var nest = model.Nest;
        if (nest == null || !CanExecute()) return Fail();
        ref readonly var r = ref SimulationRules.Frame;
        if (model.HeldIsStone)
        {
            float blocks = model.DepositStone();
            return blocks > 0f ? Complete(r.StoneDeliveryReward * blocks) : Fail();
        }
        if (model.HeldIsFuel)
        {
            float heat = model.DepositObject();
            if (!(heat > 0f)) return Fail();
            float fuelBonus = model.CompleteTask(TaskKind.BringFuel);
            return Complete(r.StoreFoodReward * heat / math.max(r.NestStorageNorm, 1e-3f) + fuelBonus);
        }
        double deliveryTime = model.CarryDuration;
        float carried = model.TakeCarried();
        float stored  = carried * model.CasteMods.StoreEfficiency;
        model.Ledger.Flows.StoreLoss += carried - stored;
        nest.Storage += stored;
        model.RecordStored(stored);
        var stats = model.Colony?.Stats;
        stats?.RecordStorageStored(stored);
        stats?.RecordInteraction(ColonyStats.Interaction.Delivered);
        stats?.RecordInteraction(ColonyStats.Interaction.DeliveredEnergy, stored);
        stats?.RecordInteraction(ColonyStats.Interaction.DeliverySeconds, deliveryTime);
        model.DepositTrail();
        model.ShareMemoryWithColony();
        if (model.TryGetFoodSite(out float2 site)) model.RecruitNearby(site, r.RecruitCount, nest.Radius);
        float foodBonus = stored > 0f ? model.CompleteTask(TaskKind.BringFood) : 0f;
        return Complete(r.StoreFoodReward * stored / math.max(r.NestStorageNorm, 1e-3f) + foodBonus);
    }
}
