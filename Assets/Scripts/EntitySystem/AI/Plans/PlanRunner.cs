using Unity.Mathematics;

public enum InterruptCause : byte { Stress = 0, Reflex = 1, Urgent = 2, Membership = 3, Other = 4, Count }

public sealed class PlanRunner
{
    private const int MaxStartAttempts = 4;

    private readonly EntityModel _model;
    private PlanProgress  _p;
    private BrainDecision _decision;
    private double _start, _navigationDelay;
    public void WaitForRoute(float dt) => _navigationDelay += dt;
    private double _achievedAt = double.NaN;
    private float  _return;
    private bool   _active;
    private bool   _ending;
    private bool   _againstAdvice;
    private double _instantTick = double.NaN;
    private int    _instantSteps;
    private float  _storage0;
    private float  _population0;
    private float  _hunger0;
    private float  _stored0;

    public PlanRunner(EntityModel model) => _model = model;

    public bool     IsActive => _active;
    public PlanKind Kind     => _active ? _p.Kind : PlanKind.Count;
    // Number of the plan last begun, from 1.
    public int      Serial   { get; private set; }

    public void Begin(in BrainDecision decision)
    {
        _p = new PlanProgress { Kind = decision.Plan, Variant = decision.Action };
        PlanCatalog.Init(ref _p);
        _p.VariantDirection = decision.Direction;
        _p.Direction        = decision.Direction;
        _p.MaxFailures = _model.PlanMaxFailures;
        _p.MaxStrikes  = _model.HuntMaxStrikes;
        _decision = decision;
        _navigationDelay = 0d;
        _start    = SimulationClock.TimeD;
        _achievedAt = double.NaN;
        _return   = 0f;
        _active   = true;
        Serial++;
        _ending   = false;
        _instantSteps = 0;
        _instantTick  = SimulationClock.TimeD;

        var ctx = _model.Brain.Context;
        _againstAdvice = PlanCatalog.IsAdvisedAgainst(decision.Plan, ctx.PlanHints) || (ctx.ExecAgainst & (1 << decision.Action)) != 0;

        BeginColonyReward();

        if (PlanCatalog.IsTravelPlan(_p.Kind) && decision.HasDirection
            && (_model.Memory == null || PlanCatalog.IsExploratory(decision.Direction)))
            ResolveDestination(decision.Direction, decision.DirOffset);

        _model.BeginHomeostasis();
        Launch(decision.Action, CommandSource.Brain);
    }

    public void Tick()
    {
        if (!_active || _ending) return;
        if (SimulationClock.TimeD >= _decision.PlanEnd + _navigationDelay) { Stop(EntityCommandStatus.Completed); return; }
        if (!_model.IsCommandRunning) Advance(EntityCommandStatus.Failed, -1);
    }

    public void Interrupt(InterruptCause cause)
    {
        if (!_active || _ending) return;
        Stop(EntityCommandStatus.Interrupted, cause);
    }

    public static float AchievedIdle(bool achieved, double achievedAt, double now)
        => achieved && !double.IsNaN(achievedAt) ? (float)math.max(now - achievedAt, 0d) : 0f;

    public void OnStepFinished(EntityCommandStatus status, float reward, int action)
    {
        if (!_active) return;
        _return += DelayedPerceptron.DiscountTime(_model.Brain.Context.Gamma(SimulationRules.Frame.ExecGammaPerSecond),
            (float)(SimulationClock.TimeD - _start)) * reward;
        if (_ending) return;
        if (status == EntityCommandStatus.Interrupted && _model.Memory != null &&
            (_model.HasDirectThreat || _model.IsHungry) && action == (int)EntityAction.MoveTo)
        {
            End(status, InterruptCause.Urgent);
            return;
        }
        Advance(status, action);
    }

    private void Advance(EntityCommandStatus status, int action)
    {
        if (!_model.IsAliveForPlan) { Stop(EntityCommandStatus.Interrupted, InterruptCause.Other); return; }

        double now = SimulationClock.TimeD;
        if (now != _instantTick) { _instantTick = now; _instantSteps = 0; }
        if (++_instantSteps > SimulationRules.Active.PlanMaxInstantSteps) { End(EntityCommandStatus.Failed); return; }
        if (SimulationClock.TimeD >= _decision.PlanEnd + _navigationDelay) { End(EntityCommandStatus.Completed); return; }
        if (AbandonUnderStress()) { End(EntityCommandStatus.Interrupted, InterruptCause.Stress); return; }

        for (int attempt = 0; attempt < MaxStartAttempts; attempt++)
        {
            int next = PlanCatalog.Next(ref _p, CurrentHints(), status, action);
            if (!_p.Achieved) _achievedAt = double.NaN;
            else if (double.IsNaN(_achievedAt)) _achievedAt = now;
            if (_p.NeedsDestination)
            {
                _p.NeedsDestination = false;
                byte dir = _p.LegDirection != (byte)DirectionKind.None ? _p.LegDirection : _decision.Direction;
                ResolveDestination(dir, _decision.DirOffset);
            }
            if (next == PlanCatalog.Complete) { End(EntityCommandStatus.Completed); return; }
            if (next == PlanCatalog.Fail)     { End(EntityCommandStatus.Failed);    return; }

            if (Launch(next, CommandSource.Plan)) return;
            status = EntityCommandStatus.Failed;
            action = next;
        }

        End(EntityCommandStatus.Failed);
    }

    private bool AbandonUnderStress()
    {
        float chance = CreatureCore.StressAbandonChance(_model.StressEffect, in SimulationRules.Frame);
        return chance > 0f && RavineRandom.RangeFloat() < chance;
    }

    private PlanHint CurrentHints()
    {
        var h = _model.PlanHints;
        if (_p.HasDestination
            && math.distance(_model.Position2D, _p.Destination) <= SimulationRules.Frame.PlanArriveRadius)
            h |= PlanHint.AtDestination;
        return h;
    }

    private void ResolveDestination(byte direction, float offset)
    {
        _p.HasDestination = false;
        _p.Hops = 0;
        if (direction == (byte)DirectionKind.Frontier && _model.Memory?.HasFrontier == true)
        {
            _p.Destination = _model.Memory.Frontier;
            _p.HasDestination = true;
            return;
        }
        if (!_model.TryResolveDirection(direction, offset, out float2 dir, out float radius)) return;
        ref readonly var r = ref SimulationRules.Frame;
        bool  anchored = PlanCatalog.IsAnchored(direction);
        float maxTravel = math.max(r.PlanMinTravel, r.PlanMaxTravel);
        float travel = anchored ? math.min(radius, maxTravel) : math.clamp(radius, r.PlanMinTravel, maxTravel);
        _p.Destination    = _model.Position2D + dir * travel;
        _p.HasDestination = true;
    }

    public void BeginColonyReward()
    {
        var colony = _model.Colony;
        _storage0    = colony != null ? colony.StorageEma : 0f;
        _population0 = colony != null ? colony.PopulationEma : 0f;
        _hunger0     = colony != null ? colony.HungerEma : 0f;
        _stored0     = _model.StoredTotal;
    }

    public float ColonyReward()
    {
        var colony = _model.Colony;
        if (colony == null || colony.IsWild || colony.MemberCount == 0) return 0f;
        ref readonly var r = ref SimulationRules.Frame;

        float own      = (_model.StoredTotal - _stored0) / math.max(r.NestStorageNorm, 1e-3f);
        float dStorage = colony.StorageEma - _storage0 - own / colony.MemberCount;
        float dPop     = (colony.PopulationEma - _population0) / math.max(r.ColonyPopulationNorm, 1f);
        float dHunger  = colony.HungerEma - _hunger0;
        return r.ColonyRewardWeight
             * (dStorage + r.ColonyPopulationWeight * dPop - r.ColonyHungerWeight * dHunger) / colony.MemberCount;
    }

    private bool Launch(int action, CommandSource source)
    {
        ref readonly var r = ref SimulationRules.Frame;
        float tempo = _model.Virology != null ? _model.Virology.Modifiers.StepTempo : 0f;
        float scale = 1f + math.max(tempo, 0f) * r.PersistStepMul - math.max(-tempo, 0f) * r.ImpulseStepMul;
        float duration = math.clamp(_decision.Duration * math.max(scale, 0.05f),
            ActionDurationTable.Min(action), ActionDurationTable.Max(action));
        var step = _decision.WithStep(action, SimulationClock.Time, duration, source == CommandSource.Brain);
        step = step.WithDirection(_p.Direction);
        if (_p.HasDestination && action == (int)EntityAction.MoveTo && PlanCatalog.IsExploratory(_p.Direction))
            step = step.WithDestination(_p.Destination);
        if (_model.TryStartCommand(action, in step, source)) return true;
        if (_active && !_ending && source == CommandSource.Brain) Advance(EntityCommandStatus.Failed, action);
        return false;
    }

    private void Stop(EntityCommandStatus status, InterruptCause cause = InterruptCause.Other)
    {
        _model.Memory?.Invalidate();
        _ending = true;
        _model.InterruptCommand();
        End(status, cause);
    }

    private void End(EntityCommandStatus status, InterruptCause cause = InterruptCause.Other)
    {
        if (!_active) return;
        _active = false;
        _ending = false;

        if (status == EntityCommandStatus.Failed) _model.NoteTaskFailure();

        var r = SimulationRules.Active;
        float total = _return + _model.HomeostaticReturn() + _model.ConsumeExtrinsicReward() + ColonyReward();
        if (_p.Achieved && status != EntityCommandStatus.Failed) total += r.PlanCompleteReward;
        _model.OnPlanEnded(_p.Kind, total, _p.Achieved);

        var brain = _model.Brain;
        brain.CompleteDecision(in _decision, total, SimulationClock.Time, status);
        brain.Context.GoalEndTime = 0f;
        var stats = _model.Colony?.Stats;
        double now = SimulationClock.TimeD;
        stats?.RecordPlan(_p.Kind, status, cause, (float)math.max(_decision.PlanEnd - _start, 0d), (float)(now - _start),
            AchievedIdle(_p.Achieved, _achievedAt, now), _againstAdvice);
        if (_model.CasteFixed && !_model.IsJuvenile) stats?.RecordCastePlan(_model.Caste, _p.Kind);
        if (_p.FailedByLegs && stats != null) stats.SeekFailLegs++;
    }
}
