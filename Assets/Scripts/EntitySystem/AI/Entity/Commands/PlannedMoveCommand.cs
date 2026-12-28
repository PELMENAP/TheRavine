using TheRavine.EntitySystem.AI.Perception;
using Unity.Mathematics;

public abstract class PlannedMoveCommand : EntityCommand
{
    private double _pauseEnd, _deadline;
    private bool _pausing, _searching, _via, _targeted;
    private float2 _start, _aim, _goal;
    private MoveIntent _intent;
    private float _radius, _speed, _cost;
    private int _failures;
    private double _progressAt;
    private float _remaining;

    protected PlannedMoveCommand(EntityModel model) : base(model) { }

    protected virtual bool PauseAfterArrival => true;
    protected virtual bool Reconsider => false;

    protected EntityCommandStatus BeginPlanned(MoveIntent intent, float2 direction, float2 target, bool hasTarget,
        float radius, float speed, float energyCost, float2 threat = default, bool hasThreat = false,
        float side = 0f, float curvature = float.NaN)
    {
        _pausing = _searching = _via = false;
        _failures = 0;
        _start = model.Position2D;
        _aim = hasTarget ? target : _start + math.normalizesafe(direction) * radius;
        float remaining = math.max(0f, decision.EndTime - SimulationClock.Time);
        float travel = radius / math.max(speed * model.SpeedMul, SimulationRules.Frame.TimingMinSpeed) * SimulationRules.Frame.LegTimeSlack;
        if (travel > remaining)
        {
            remaining = travel;
            ExtendWatchdog(SimulationClock.TimeD + travel);
        }
        _targeted = hasTarget && model.Memory != null;
        if (_targeted)
        {
            _intent = intent;
            _goal = target;
            _radius = radius;
            _speed = speed;
            _cost = energyCost;
            _deadline = SimulationClock.TimeD + remaining;
            return ContinueRoute();
        }
        if (hasThreat && model.Memory != null)
        {
            float2 escape = model.Memory.Escape(_start, direction);
            if (math.dot(escape, direction) > 0f) direction = escape;
        }
        StartPlannedMove(intent, direction, target, hasTarget, radius, speed, remaining, energyCost,
            threat, hasThreat, side, curvature);
        return EntityCommandStatus.Running;
    }

    private EntityCommandStatus ContinueRoute()
    {
        if (Elapsed(_deadline)) return Fail();
        _start = model.Position2D;
        var memory = model.Memory;
        _aim = _goal;
        var result = memory == null ? SpatialMemory.Result.Local : memory.Route(_start, _goal, _intent, out _aim);
        _searching = result == SpatialMemory.Result.Searching;
        if (_searching) return EntityCommandStatus.Running;
        _via = result == SpatialMemory.Result.Waypoint;
        ref readonly var r = ref SimulationRules.Frame;
        float radius = math.min(_radius, r.PlannerRadiusMax);
        float2 delta = _aim - _start;
        if (memory != null && !_via && memory.Known(_goal) < r.SpatialUnfamiliar)
            radius = math.min(radius, math.max(model.PerceivedRadius, r.SpatialCellSize));
        if (memory != null && !_via && memory.Avoid(_start, _goal))
        {
            delta = memory.Explore(_start, model.Heading, delta);
            _aim = _start + delta * math.min(radius, r.SpatialCellSize);
            _via = true;
        }
        else if (math.length(delta) > radius)
        {
            _aim = _start + math.normalizesafe(delta) * radius;
            _via = true;
        }
        _progressAt = SimulationClock.TimeD;
        _remaining = math.distance(_start, _aim);
        StartPlannedMove(_intent, delta, _aim, true, radius, _speed, (float)(_deadline - SimulationClock.TimeD), _cost);
        return EntityCommandStatus.Running;
    }

    protected override EntityCommandStatus OnTick(float dt)
    {
        if (_pausing) return Elapsed(_pauseEnd) ? Complete() : EntityCommandStatus.Running;
        if (_targeted && Reconsider)
        {
            model.Planner?.Cancel(model);
            model.Motor.Stop();
            model.Memory?.Invalidate();
            return Complete();
        }
        if (_searching) return ContinueRoute();
        if (!TryFinishMove(out var move, out bool cut))
        {
            if (_targeted && model.Memory != null && model.Motor.IsMoving)
            {
                ref readonly var r = ref SimulationRules.Frame;
                float distance = math.distance(model.Position2D, _aim);
                if (model.Planner?.WaitingForTerrain(model) == true || distance + r.SpatialProgress < _remaining)
                {
                    _remaining = distance;
                    _progressAt = SimulationClock.TimeD;
                }
                else if (distance > r.DirectionMinDistance && Elapsed(_progressAt + r.SpatialProgressSeconds))
                {
                    model.Motor.Stop();
                    model.Memory.Stuck(model.Position2D, _aim);
                    return ++_failures > r.PlannerMaxReplans ? Fail() : ContinueRoute();
                }
            }
            return EntityCommandStatus.Running;
        }
        if (cut) return Interrupted();

        var memory = model.Memory;
        if (memory != null)
        {
            float2 self = model.Position2D;
            int before = memory.FailedMoves;
            memory.Outcome(_start, self, _aim, in move);
            bool failed = before != memory.FailedMoves;
            if (_targeted && !failed && memory.Looping && math.distance(self, _goal) >= math.distance(_start, _goal))
            {
                memory.Stuck(self, _goal);
                failed = true;
            }
            if (_targeted && (_via || failed))
            {
                if (failed && ++_failures > SimulationRules.Frame.PlannerMaxReplans) return Fail();
                if (math.distance(self, _goal) > SimulationRules.Frame.DirectionMinDistance) return ContinueRoute();
            }
        }
        if (TryReplanBlocked(in move)) return EntityCommandStatus.Running;
        var status = OnArrived(in move);
        if (status != EntityCommandStatus.Completed || !PauseAfterArrival) return status;

        _pauseEnd = PauseUntil();
        _pausing  = true;
        return Elapsed(_pauseEnd) ? Complete() : EntityCommandStatus.Running;
    }

    protected virtual EntityCommandStatus OnArrived(in MoveResult move) => Complete();

    protected override void OnCancel()
    {
        _pausing = _searching = false;
        model.Memory?.Invalidate();
    }
}
