using Unity.Mathematics;

public class RestCommand : EntityCommand
{
    private static readonly EntityModel[] Nearby = new EntityModel[16];
    private double _prev;
    private float  _rested;

    public RestCommand(EntityModel model) : base(model) { }

    protected override EntityCommandStatus OnBegin()
    {
        if (model.RestBlockedByHunger) return FailBlocked(SimulationRules.Active);
        model.Motor.Stop();
        _prev   = SimulationClock.TimeD;
        _rested = 0f;
        return EntityCommandStatus.Running;
    }

    private EntityCommandStatus FailBlocked(SimulationRules r)
    {
        model.Colony?.Stats.RecordRestFailBlocked();
        return Fail(r.InfeasibleActionReward);
    }

    protected override EntityCommandStatus OnTick(float dt)
    {
        var r     = SimulationRules.Active;
        var stats = model.Stats;
        if (model.RestBlockedByHunger) return FailBlocked(r);

        double end = decision.EndTime;
        double t   = math.min(SimulationClock.TimeD, end);
        float step = (float)(t - _prev);
        if (step > 0f)
        {
            _prev = t;
            _rested += step;
            if (SimulationRules.Frame.SocialReliefEnabled && model.Plan.Kind == PlanKind.Rest) RelieveWithKin(r, step);
            ref readonly var frame = ref SimulationRules.Frame;
            float aura = CreatureCore.NurseAura(model.Nest, model.IsAtNest, in frame);
            float spent = CreatureCore.StepRestHeal(stats, step, model.IsAtNest, model.RestHealMul, aura, in frame);
            if (spent > 0f) model.Ledger.Flows.RestHeal += spent;
        }

        if (t < end) return EntityCommandStatus.Running;

        float factor = RestFactor(r);
        model.Brain.Context.GoalRestScore += factor;
        return Complete(r.RestRewardPerSecond * _rested * factor);
    }

    private void RelieveWithKin(SimulationRules r, float step)
    {
        int resting = RestingKin(r);
        if (resting <= 0) return;
        float rate = math.min(r.RestReliefCap, r.RestReliefRate * resting);
        model.RelieveStress(rate * step, ColonyStats.ReliefKind.Rest);
    }

    private int RestingKin(SimulationRules r)
    {
        int found = model.Perception.FindEntitiesInRadius(model.Motor.Position(), model, r.CrowdRadius, Nearby);
        int resting = 0;
        for (int i = 0; i < found; i++)
        {
            var e = Nearby[i];
            Nearby[i] = null;
            if (e == null || e.Colony != model.Colony || !e.IsCommandRunning || e.LastAction != EntityAction.Rest) continue;
            resting++;
        }
        return resting;
    }

    private float RestFactor(SimulationRules r)
    {
        int resting = RestingKin(r);
        float social = 1f + r.RestSocialBonus * math.min(resting, r.RestSocialMax);
        return social * (model.IsNight && model.IsAtNest ? r.RestNightMul : 1f);
    }
}
