public enum CommandSource : byte
{
    Brain    = 0,
    Instinct = 1,
    Plan     = 2,
    Count,
}

public sealed class EntityCommandRunner
{
    private readonly EntityModel _model;
    private IEntityCommand _current;
    private BrainDecision  _decision;
    private CommandSource  _source;
    private double         _lastTick;

    private readonly int[] _startedBySource = new int[(int)CommandSource.Count];

    public EntityCommandRunner(EntityModel model) => _model = model;

    public bool IsRunning => _current != null;
    public CommandSource CurrentSource => _source;
    public int CurrentAction => _current != null ? _decision.Action : -1;
    public byte CurrentDirection => _current != null ? _decision.Direction : (byte)DirectionKind.None;
    public int StartedBy(CommandSource source) => _startedBySource[(int)source];

    public void Start(IEntityCommand command, in BrainDecision decision, CommandSource source)
    {
        Interrupt();

        _model.Travelling = _model.FamiliarTrip = false;
        _model.TravelDistance = _model.TravelEnergy = 0f;
        _current  = command;
        _decision = decision;
        _source   = source;
        _lastTick = SimulationClock.TimeD;
        _startedBySource[(int)source]++;
        var stats = _model.Colony?.Stats;
        stats?.RecordCommand(source);
        stats?.RecordCommandStress(_model.StressLevel > CreatureCore.StressCalm, source);
        stats?.RecordAction(decision.Action);
        stats?.RecordActionSource(decision.Action, source);
        if (source == CommandSource.Brain && decision.RareAction)
            stats?.RecordInteraction(ColonyStats.Interaction.RareActionStarted);
        _model.NoteCommandStart(decision.Action);

        var status = command.Begin(in decision, source);
        if (status != EntityCommandStatus.Running && ReferenceEquals(_current, command))
            Finish(status);
    }

    public void Tick()
    {
        var command = _current;
        if (command == null) return;

        double now = SimulationClock.TimeD;
        float  dt  = (float)(now - _lastTick);
        _lastTick = now;

        if (command is IdleCommand && _decision.Plan != PlanKind.Rest && _model.Planner != null)
            _model.Planner.Navigation.IdleSeconds += dt;
        var status = command.Tick(dt);
        if (status != EntityCommandStatus.Running && ReferenceEquals(_current, command))
            Finish(status);
    }

    public void Interrupt()
    {
        var command = _current;
        if (command == null) return;

        command.Cancel();
        if (ReferenceEquals(_current, command))
            Finish(EntityCommandStatus.Interrupted);
    }

    public void Abandon()
    {
        var command = _current;
        _current = null;
        command?.Cancel();
    }

    private void Finish(EntityCommandStatus status)
    {
        var command = _current;
        _current = null;
        var nav = _model.Planner?.Navigation;
        if (nav != null && (_model.Travelling || command is MoveToCommand))
        {
            if (status == EntityCommandStatus.Completed && _model.TravelDistance > 0f)
            {
                nav.Arrivals++;
                nav.Distance += _model.TravelDistance;
                nav.Energy += _model.TravelEnergy;
                if (_model.FamiliarTrip)
                {
                    nav.FamiliarArrivals++;
                    nav.FamiliarDistance += _model.TravelDistance;
                    nav.FamiliarEnergy += _model.TravelEnergy;
                }
            }
            else if (status == EntityCommandStatus.Failed) nav.Failed++;
            else if (status == EntityCommandStatus.Interrupted) nav.Interrupted++;
        }
        _model.PersonalMemory?.EndTrip();
        _model.PersonalMemory?.Invalidate();
        var stats = _model.Colony?.Stats;
        if (stats != null)
        {
            int action = _decision.Action;
            if (_source == CommandSource.Brain && _decision.RareAction)
            {
                if (status == EntityCommandStatus.Completed) stats.RecordInteraction(ColonyStats.Interaction.RareActionCompleted);
                stats.RecordInteraction(ColonyStats.Interaction.RareActionReward, command.Reward);
            }
            if (status == EntityCommandStatus.Completed)
            {
                stats.RecordCompleted(action);
                _model.AwardSkillXp(action);
            }
            else if (status == EntityCommandStatus.Failed)
            {
                stats.RecordFailed(action);
                if (_model.IsGuest) stats.RecordGuestFailed();
            }
            else if (status == EntityCommandStatus.Interrupted) stats.RecordInterrupted(action);
        }
        _model.OnCommandFinished(_source, status, command.Reward, _decision.Action);
    }
}
