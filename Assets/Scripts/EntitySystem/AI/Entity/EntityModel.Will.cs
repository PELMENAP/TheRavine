using Unity.Mathematics;

// Holding a reflex back: the brain answers it with a plan, and the body pays while the reflex presses.
public partial class EntityModel
{
    private bool   _asksBrain;
    private uint   _askedBit;
    private float  _askedForce;
    private BrainDecision _askedReflex;
    private bool   _reflexAnswered;
    private InstinctAnswer _reflexAnswer;
    private int    _yieldDecision;
    private bool   _holdsReflex;
    private double _heldPanicTime = double.NaN;

    public bool AsksBrain => _asksBrain;

    private void StepWill(in InstinctOutput output)
    {
        _asksBrain      = false;
        _reflexAnswered = false;
        Brain.Context.ReflexAsked = false;

        for (int g = 0; g < InputVectorizer.DemandSlots; g++) LastInput[InputVectorizer.DemandOffset + g] = output.Demand[g];

        _holdsReflex = output.HeldForce > 0f;
        if (_holdsReflex)
        {
            float spent = CreatureCore.PayWill(Stats, output.HeldForce, _cycleDt, in SimulationRules.Frame, out float stress, Practice.WillCost);
            if (spent > 0f) _practiceTime.Will(this, _cycleDt);
            if (_ledger != null) _ledger.Flows.Will += spent;
            AddStress(stress, ColonyStats.StressSource.Will);
            var stats = Colony?.Stats;
            if (stats != null) stats.WillEnergy += spent;
            if ((output.Held & InstinctBits.Panic) != 0) _heldPanicTime = SimulationClock.TimeD;
        }

        if (double.IsNaN(_heldPanicTime) || SimulationClock.TimeD - _heldPanicTime < ColonyStats.WillSurvivalSeconds) return;
        _heldPanicTime = double.NaN;
        if (Colony != null) Colony.Stats.WillPanicSurvived++;
    }

    // A reflex the body cannot carry out has nothing to ask about.
    private bool TryAskBrain(in InstinctOutput output)
    {
        var reflex = ReflexCommand(in output);
        var command = (uint)reflex.Action < (uint)_commands.Length ? _commands[reflex.Action] : null;
        if (command == null || !command.CanExecute(in reflex)) return false;

        _plan.Interrupt(InterruptCause.Reflex);
        _runner.Interrupt();

        var ctx = Brain.Context;
        ctx.ReflexAsked = true;
        ctx.Will        = 0f;
        ctx.GoalEndTime = 0f;
        _asksBrain   = true;
        _askedBit    = output.Mask;
        _askedForce  = output.Force;
        _askedReflex = reflex;
        var stats = Colony?.Stats;
        if (stats != null) stats.WillContests[InstinctBits.GroupOf(_askedBit)]++;
        return true;
    }

    private void AnswerReflex(bool decided, in BrainDecision decision)
    {
        ref readonly var r = ref SimulationRules.Frame;
        var ctx = Brain.Context;
        _asksBrain      = false;
        ctx.ReflexAsked = false;

        bool held = decided && ctx.Will > _askedForce && CreatureCore.WillCanPay(Stats.En, in r);
        if (held)
        {
            StartDecision(in decision);
            _holdsReflex = true;
            if (_askedBit == InstinctBits.Panic) _heldPanicTime = SimulationClock.TimeD;
            var stats = Colony?.Stats;
            if (stats != null) stats.WillHeld[InstinctBits.GroupOf(_askedBit)]++;
        }
        else
        {
            _yieldDecision = decided ? Brain.YieldToReflex(in decision) : 0;
            BeginHomeostasis();
            _plan.BeginColonyReward();
            if (!TryStartCommand(_askedReflex.Action, in _askedReflex, CommandSource.Instinct)) SettleYield(0f);
        }

        _reflexAnswer = new InstinctAnswer
        {
            Bit        = _askedBit,
            Held       = held,
            Will       = ctx.Will,
            PlanSerial = _plan.Serial,
            Until      = _cycleNow + r.WillContestCooldown,
        };
        _reflexAnswered = true;
    }

    public bool TryTakeReflexAnswer(out InstinctAnswer answer)
    {
        answer = _reflexAnswer;
        bool answered = _reflexAnswered;
        _reflexAnswered = false;
        return answered;
    }

    private void SettleYield(float reward)
    {
        int decision = _yieldDecision;
        if (decision == 0) return;
        _yieldDecision = 0;

        float total = reward + HomeostaticReturn() + ConsumeExtrinsicReward() + _plan.ColonyReward();
        Brain.Context.EnergyNorm = EffectiveEnergyNorm;
        Brain.CompleteYield(decision, total, SimulationClock.Time);
    }

    public void NoteWillAtDeath()
    {
        var stats = Colony?.Stats;
        if (stats == null) return;
        if (_holdsReflex) stats.WillHeldDeaths++;
        if (!double.IsNaN(_heldPanicTime)) stats.WillPanicDied++;
        _heldPanicTime = double.NaN;
    }
}
