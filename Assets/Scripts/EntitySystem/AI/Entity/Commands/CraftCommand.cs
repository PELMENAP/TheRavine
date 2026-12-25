// Works the time of the mix and then makes the attempt. A work that is broken off has spent nothing.
public class CraftCommand : EntityCommand
{
    private CraftMix _mix;
    private CraftAmbient _ambient;
    private double _end;

    public CraftCommand(EntityModel model) : base(model) { }

    public override bool CanExecute() => model.CanCraft;

    protected override EntityCommandStatus OnBegin()
    {
        if (!model.TryBeginCraft(decision.DirOffset, out _mix, out _ambient)) return Fail();
        model.Motor.Stop();
        _end = SimulationClock.TimeD + CraftLaw.SecondsOf(_mix.TotalUnits, in SimulationRules.Frame);
        ExtendWatchdog(_end);
        return EntityCommandStatus.Running;
    }

    protected override EntityCommandStatus OnTick(float dt)
    {
        if (!Elapsed(_end)) return EntityCommandStatus.Running;
        return model.TryFinishCraft(in _mix, _ambient, out float worth) ? Complete(worth) : Fail();
    }
}
