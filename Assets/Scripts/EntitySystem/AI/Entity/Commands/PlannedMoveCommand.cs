using TheRavine.EntitySystem.AI.Perception;
using Unity.Mathematics;

public abstract class PlannedMoveCommand : EntityCommand
{
    private double _pauseEnd, _deadline;
    private bool _pausing, _searching, _via, _targeted;
    private float2 _start, _aim, _goal;
    private MoveIntent _intent;
    private float _radius, _speed, _cost, _side, _curvature;
    private float2 _threatPosition;
    private bool _hasThreat;
    private int _failures;
    private double _progressAt;
    private float _remaining;

    protected PlannedMoveCommand(EntityModel model) : base(model) { }

    protected override bool WaitingForRoute => _searching;
    protected override void DelayMovement(float dt) => _deadline += dt;
    protected virtual float InteractionRange => SimulationRules.Frame.DirectionMinDistance;
    protected virtual bool PauseAfterArrival => true;
    protected virtual EntityCommandStatus? Review() => null;

    protected EntityCommandStatus Redirect(float2 target)
    {
        StopLeg();
        model.Memory?.Invalidate();
        _goal = target;
        return ContinueRoute();
    }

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
        if (model.Memory != null && hasTarget)
            travel = math.max(travel, math.distance(_start, target) / math.max(speed * model.SpeedMul, SimulationRules.Frame.TimingMinSpeed) * SimulationRules.Frame.LegTimeSlack);
        if (travel > remaining)
        {
            remaining = travel;
            ExtendWatchdog(SimulationClock.TimeD + travel);
        }
        _targeted = hasTarget && model.Memory != null;
        if (_targeted && !model.Travelling)
            model.FamiliarTrip = model.Memory.Known(target) >= SimulationRules.Frame.SpatialFamiliar;
        if (_targeted)
        {
            _intent = intent;
            _side = side;
            _curvature = curvature;
            _threatPosition = threat;
            _hasThreat = hasThreat;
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
        model.Memory?.Aim(_aim, intent == MoveIntent.Wander);
        StartPlannedMove(intent, direction, target, hasTarget, radius, speed, remaining, energyCost,
            threat, hasThreat, side, curvature);
        return EntityCommandStatus.Running;
    }

    private EntityCommandStatus ContinueRoute()
    {
        if (Elapsed(_deadline))
        {
            if (_failures > 0) model.Memory?.Reject(_goal);
            return Fail();
        }
        _start = model.Position2D;
        var memory = model.Memory;
        _aim = _goal;
        var result = memory == null ? SpatialMemory.Result.Local : memory.Route(_start, _goal, _intent, out _aim, model.IsHungry || model.HasDirectThreat);
        _searching = result == SpatialMemory.Result.Searching;
        if (_searching) return EntityCommandStatus.Running;
        if (result == SpatialMemory.Result.Unreachable)
        {
            memory.Reject(_goal);
            return Fail();
        }
        _via = result == SpatialMemory.Result.Waypoint;
        ref readonly var r = ref SimulationRules.Frame;
        float radius = math.min(_radius, r.PlannerRadiusMax);
        float2 delta = _aim - _start;
        if (memory != null && !_via && memory.Known(_goal) < r.SpatialUnfamiliar)
            radius = math.min(radius, math.max(model.PerceivedRadius, r.SpatialCellSize));
        if (memory != null && !_via && memory.Avoid(_start, _goal))
        {
            if (++_failures > r.PlannerMaxReplans) { memory.Reject(_goal); return Fail(); }
            delta = memory.Explore(_start, model.Heading, delta);
            if (memory.Avoid(_start, _start + delta * r.SpatialCellSize)) { memory.Reject(_goal); return Fail(); }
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
        StartPlannedMove(_intent, delta, _aim, true, radius, _speed, (float)(_deadline - SimulationClock.TimeD), _cost,
            _threatPosition, _hasThreat, _side, _curvature);
        return EntityCommandStatus.Running;
    }

    protected override EntityCommandStatus OnTick(float dt)
    {
        if (_pausing) return Elapsed(_pauseEnd) ? Complete() : EntityCommandStatus.Running;
        if (_targeted && Review() is EntityCommandStatus review)
        {
            if (review != EntityCommandStatus.Running)
            {
                StopLeg();
                model.Memory?.Invalidate();
            }
            return review;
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
                    StopLeg();
                    model.Memory.Stuck(model.Position2D, _aim);
                    if (++_failures > r.PlannerMaxReplans) { model.Memory.Reject(_goal); return Fail(); }
                    return ContinueRoute();
                }
            }
            return EntityCommandStatus.Running;
        }
        if (cut) return Interrupted();

        var memory = model.Memory;
        if (memory != null)
        {
            float2 self = model.Position2D;
            if (move.Unavailable) return Fail();
            int before = memory.FailedMoves;
            memory.Outcome(_start, self, _aim, in move);
            bool failed = before != memory.FailedMoves;
            if (_targeted && !failed && memory.Looping && math.distance(self, _goal) >= math.distance(_start, _goal))
            {
                memory.Stuck(self, _goal);
                failed = true;
            }
            if (_targeted && math.distance(self, _goal) > InteractionRange)
            {
                if (failed && ++_failures > SimulationRules.Frame.PlannerMaxReplans) { memory.Reject(_goal); return Fail(); }
                return ContinueRoute();
            }
        }
        if (!_targeted && TryReplanBlocked(in move)) return EntityCommandStatus.Running;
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
        model.Memory?.EndTrip();
        model.Memory?.Invalidate();
    }
}
