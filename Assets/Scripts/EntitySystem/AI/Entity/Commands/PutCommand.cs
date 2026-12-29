using Unity.Mathematics;

public class PutCommand : EntityCommand
{
    private long _machine;
    private float2 _machineAt;
    private double _end;

    public PutCommand(EntityModel model) : base(model) { }

    public override bool CanExecute() => (model.Carrying > 0f || model.HeldIsFuel || model.HeldIsStone || model.HoldsStorableFood) && model.IsAtNest;

    public override bool CanExecute(in BrainDecision d) => CanExecute() || (d.Plan == PlanKind.Handle && model.CanPutThing);

    // At the nest a deposit is one way to put a thing among others; a bare load has no other there.
    private bool Deposits => CanExecute() && (decision.Plan != PlanKind.Handle || decision.Direction == (byte)DirectionKind.Nest || !model.HasHeldObject);

    protected override EntityCommandStatus OnBegin()
    {
        if (!Deposits && decision.Plan == PlanKind.Handle && model.CanSpin) return BeginSpin();
        if (!Deposits && decision.Plan == PlanKind.Handle)
            return model.TryPutThing(decision.Direction, decision.DirOffset) ? Complete() : Fail();

        var nest = model.Nest;
        if (nest == null || !CanExecute()) return Fail();
        ref readonly var r = ref SimulationRules.Frame;
        if (model.HeldIsStone)
        {
            float blocks = model.DepositStone();
            if (model.Colony != null) model.Colony.ProducedStone += blocks;
            if (blocks > 0f && model.Planner != null) model.Planner.Navigation.Materials++;
            return blocks > 0f ? Complete(r.StoneDeliveryReward * blocks) : Fail();
        }
        if (model.HeldIsFuel)
        {
            float fuelNeed = model.BountyNeed(TaskKind.BringFuel);
            float heat = model.DepositObject();
            if (heat > 0f && model.Planner != null) model.Planner.Navigation.Fuel++;
            if (!(heat > 0f)) return Fail();
            float fuelBonus = model.CompleteTask(TaskKind.BringFuel, heat, fuelNeed);
            return Complete(r.StoreFoodReward * heat / math.max(r.NestStorageNorm, 1e-3f) + fuelBonus);
        }
        if (!(model.Carrying > 0f)) model.PackHeldFood();
        double deliveryTime = model.CarryDuration;
        model.NoteLoadMoved();
        float carried = model.TakeCarried();
        float stored  = carried * model.CasteMods.StoreEfficiency;
        model.Ledger.Flows.StoreLoss += carried - stored;
        float foodNeed = model.BountyNeed(TaskKind.BringFood);
        nest.Storage += stored;
        model.RecordStored(stored);
        if (stored > 0f && model.Planner != null) model.Planner.Navigation.Food++;
        var stats = model.Colony?.Stats;
        stats?.RecordStorageStored(stored);
        stats?.RecordInteraction(ColonyStats.Interaction.Delivered);
        stats?.RecordInteraction(ColonyStats.Interaction.DeliveredEnergy, stored);
        stats?.RecordInteraction(ColonyStats.Interaction.DeliverySeconds, deliveryTime);
        model.DepositTrail();
        model.ShareMemoryWithColony();
        if (model.TryGetFoodSite(out float2 site)) model.RecruitNearby(site, r.RecruitCount, nest.Radius);
        float foodBonus = stored > 0f ? model.CompleteTask(TaskKind.BringFood, stored, foodNeed) : 0f;
        return Complete(r.StoreFoodReward * stored / math.max(r.NestStorageNorm, 1e-3f) + foodBonus);
    }

    private EntityCommandStatus BeginSpin()
    {
        if (!model.TryBeginSpin(out _machine, out _machineAt)) return Fail();
        model.Motor.Stop();
        _end = SimulationClock.TimeD + SimulationRules.Active.SlotSpinSeconds;
        ExtendWatchdog(_end);
        return EntityCommandStatus.Running;
    }

    // Only a coin in a machine takes time; a spin that is broken off has cost nothing.
    protected override EntityCommandStatus OnTick(float dt)
    {
        if (!Elapsed(_end)) return EntityCommandStatus.Running;
        return model.TryFinishSpin(_machine, in _machineAt, out float worth) ? Complete(worth) : Fail();
    }
}
