using Unity.Mathematics;

using TheRavine.EntityControl;
using TheRavine.SFX.Audio;

public class RestCommand : EntityCommand
{
    private static readonly EntityModel[] Nearby = new EntityModel[16];
    private double _prev;
    private float  _rested;
    private float  _breath;
    private GuestRest _guest;
    private WorldEconomy _economy;
    private ColonyRegistry _colonies;

    public RestCommand(EntityModel model) : base(model) { }

    protected override EntityCommandStatus OnBegin()
    {
        if (model.RestBlockedByHunger) return FailBlocked(SimulationRules.Active);
        model.Motor.Stop();
        _economy = ServiceLocator.Services.TryGet(out WorldEconomy economy) ? economy : null;
        _colonies = _economy != null && ServiceLocator.Services.TryGet(out ColonyRegistry colonies) ? colonies : null;
        _prev   = SimulationClock.TimeD;
        _rested = 0f;
        _breath = 0f;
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
            if (WorldContactAudio.BreathDue(ref _breath, step))
                WorldContactAudio.SubmitAct(SoundCue.Breath, model.Motor.Position());
            if (SimulationRules.Frame.SocialReliefEnabled && model.Plan.Kind == PlanKind.Rest) RelieveWithKin(r, step);
            ref readonly var frame = ref SimulationRules.Frame;
            NestState nest = model.Nest;
            bool served = model.IsAtNest;
            if (!served && TryGuestRest(step, in frame, out NestState host))
            {
                nest = host;
                served = true;
            }
            float aura = CreatureCore.NurseAura(nest, served, in frame);
            float spent = CreatureCore.StepRestHeal(stats, step, served, model.RestHealMul, aura, in frame);
            if (spent > 0f) model.Ledger.Flows.RestHeal += spent;
        }

        if (t < end) return EntityCommandStatus.Running;

        float factor = RestFactor(r);
        model.Brain.Context.GoalRestScore += factor;
        return Complete(r.RestRewardPerSecond * _rested * factor);
    }

    // A guest whose colony pays heals as at its own nest; nothing is charged while there is nothing to heal.
    private bool TryGuestRest(float step, in SimulationRules.RulesFrame frame, out NestState nest)
    {
        nest = null;
        if (_colonies == null || model.Colony == null || !CreatureCore.CanHeal(model.Stats, in frame)) return false;
        ColonyState host = SiteServices.HostAt(_colonies, model.Colony, model.Position2D);
        if (!_guest.Step(_economy, host, WorldEconomy.AccountOf(model.Colony), step, SimulationRules.Active)) return false;
        nest = host.Nest;
        return true;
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
